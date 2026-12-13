#!/usr/bin/env python3
"""Exercise a disposable Compose stack using synthetic data, without model calls."""

import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import ssl
import subprocess
import time
import urllib.error
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
BASE = "https://localhost:8443"


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def compose(*args):
    subprocess.run(
        ["docker", "compose", "--env-file", str(ROOT / "deployment/local/compose.env"), *args],
        cwd=ROOT, check=True,
    )


def request(opener, method, path, expected, *, token=None, payload=None, body=None, content_type=None):
    headers = {}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if payload is not None:
        body = json.dumps(payload).encode("utf-8")
        content_type = "application/json"
    if content_type:
        headers["Content-Type"] = content_type
    req = urllib.request.Request(BASE + path, data=body, headers=headers, method=method)
    try:
        with opener.open(req, timeout=30) as response:
            status, data = response.status, response.read()
    except urllib.error.HTTPError as error:
        status = error.code
        # Don't print response bodies, which can contain tokens or diagnostics.
        error.close()
        data = b""
    if status != expected:
        raise RuntimeError(f"{method} {path}: expected HTTP {expected}, got {status}")
    return data


def wait_ready(opener):
    deadline = time.monotonic() + 150
    last = "not started"
    while time.monotonic() < deadline:
        try:
            page = request(opener, "GET", "/", 200)
            if b"/assets/" not in page:
                raise RuntimeError("Gateway did not serve the built SPA")
            # An SPA fallback returning HTML 200 is not a functioning REST route.
            request(opener, "GET", "/api/users/me", 401)
            return
        except (RuntimeError, OSError, urllib.error.URLError) as error:
            last = str(error)
            time.sleep(2)
    raise RuntimeError(f"Gateway readiness timed out: {last}")


def account(opener, role):
    suffix = secrets.token_hex(5)
    login = f"ci{role.lower()}{suffix}"
    email = f"{login}@example.com"
    password = "Aa1!" + secrets.token_hex(12)
    request(opener, "POST", "/api/auth/register", 201, payload={
        "login": login, "email": email, "password": password,
        "fullName": f"CI {role}", "role": role,
    })
    auth = json.loads(request(opener, "POST", "/api/auth/login", 200,
                              payload={"email": email, "password": password}))
    token, user_id = auth["token"], auth["user"]["id"]
    if not token or not user_id:
        raise RuntimeError("Login response did not contain expected identity")
    request(opener, "GET", "/api/users/me", 200, token=token)
    return token, user_id


def pdf_fixture():
    """A tiny valid single-page PDF, generated without real student content."""
    stream = b"BT /F1 12 Tf 50 750 Td (SGS CI synthetic submission) Tj ET\n"
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
        b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"endstream",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ]
    pdf = bytearray(b"%PDF-1.4\n")
    offsets = []
    for index, obj in enumerate(objects, 1):
        offsets.append(len(pdf))
        pdf += f"{index} 0 obj\n".encode() + obj + b"\nendobj\n"
    xref = len(pdf)
    pdf += b"xref\n0 6\n0000000000 65535 f \n"
    for offset in offsets:
        pdf += f"{offset:010d} 00000 n \n".encode()
    pdf += f"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()
    return bytes(pdf)


def multipart(pdf, user_id, assignment_id):
    boundary = "sgs-ci-" + secrets.token_hex(16)
    chunks = []
    for field, value in (("UserId", user_id), ("AssignmentId", assignment_id)):
        chunks.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{field}"\r\n\r\n{value}\r\n'.encode())
    chunks.append(f'--{boundary}\r\nContent-Disposition: form-data; name="File"; filename="ci-synthetic.pdf"\r\nContent-Type: application/pdf\r\n\r\n'.encode())
    chunks.extend([pdf, f"\r\n--{boundary}--\r\n".encode()])
    return b"".join(chunks), f"multipart/form-data; boundary={boundary}"


def main():
    # This script recreates containers. Never run it against a real deployment.
    if not re.fullmatch(r"sgs-ci-[a-z0-9-]+", os.environ.get("COMPOSE_PROJECT_NAME", "")):
        raise SystemExit("Use only a dedicated disposable sgs-ci-* Compose project")
    ca = ROOT / "deployment/local/ca.crt"
    opener = urllib.request.build_opener(
        urllib.request.ProxyHandler({}), NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context(cafile=str(ca))),
    )
    wait_ready(opener)
    # Check network reachability and certificate trust from the actual API container.
    # This does not exercise a model or prove gRPC grading correctness.
    for host in ("document-processing", "semantic-analysis"):
        compose("exec", "-T", "academic-api", "curl", "--noproxy", "*", "--fail", "--silent",
                "--show-error", "--max-time", "10", "--http2", "--cacert", "/run/sgs-tls/ca.crt",
                f"https://{host}:8443/health/live")

    teacher_token, _ = account(opener, "Teacher")
    student_token, student_id = account(opener, "Student")
    course = json.loads(request(opener, "POST", "/api/courses/create", 201, token=teacher_token,
                                payload={"title": "CI synthetic course", "description": "Disposable CI smoke test course"}))
    group = json.loads(request(opener, "POST", "/api/groups", 201, token=teacher_token,
                               payload={"name": "CI synthetic group", "description": "Disposable test group"}))
    due = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(days=7)).isoformat()
    assignment = json.loads(request(opener, "POST", "/api/assignments/create", 201, token=teacher_token, payload={
        "groupId": group["id"], "courseId": course["id"], "title": "CI synthetic assignment",
        "description": "Upload a generated smoke test PDF", "maxAttempts": 1, "dueDate": due,
    }))
    pdf = pdf_fixture()
    payload, content_type = multipart(pdf, student_id, assignment["id"])
    doc = json.loads(request(opener, "POST", "/api/documents/upload", 201,
                             token=student_token, body=payload, content_type=content_type))
    if not re.fullmatch(r"dp-v1:[0-9a-f]{64}", doc.get("filePath", "")):
        raise RuntimeError("Upload did not produce a remote storage reference")
    path = f"/api/documents/{doc['id']}"
    expected_hash = hashlib.sha256(pdf).hexdigest()

    def verify_document():
        metadata = json.loads(request(opener, "GET", path, 200, token=student_token))
        if metadata["id"] != doc["id"] or metadata["filePath"] != doc["filePath"]:
            raise RuntimeError("Persisted document metadata changed")
        downloaded = request(opener, "GET", path + "/download", 200, token=student_token)
        if hashlib.sha256(downloaded).hexdigest() != expected_hash or downloaded != pdf:
            raise RuntimeError("Downloaded PDF differs from uploaded bytes")

    verify_document()
    print("Verified authenticated REST upload/download through real gRPC storage", flush=True)
    # Recreate every container, including PostgreSQL, while retaining named volumes.
    compose("down")
    compose("up", "--no-build", "-d")
    wait_ready(opener)
    verify_document()
    print("Verified database and document persistence across recreation", flush=True)
    request(opener, "DELETE", path, 200, token=student_token)
    # The existing controller returns 404 if the document lookup fails on download.
    request(opener, "GET", path + "/download", 404, token=student_token)
    print("Verified deletion. No model requests performed.", flush=True)


if __name__ == "__main__":
    main()
