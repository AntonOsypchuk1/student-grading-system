#!/bin/sh
# Generate local-only TLS material and Compose secrets; never overwrite existing data.
set -eu
umask 077
base=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
target="$base/local"
if [ -e "$target" ]; then
    printf '%s\n' 'deployment/local already exists. Reuse it; do not rotate database credentials accidentally.' >&2
    exit 1
fi
staging=$(mktemp -d "$base/.local-XXXXXX")
trap 'rm -rf "$staging"' EXIT HUP INT TERM
cd "$staging"
cat > ca.cnf <<'CNF'
[req]
prompt = no
distinguished_name = dn
x509_extensions = ca_ext
[dn]
CN = SGS local development CA
[ca_ext]
basicConstraints = critical, CA:true, pathlen:0
keyUsage = critical, keyCertSign, cRLSign
subjectKeyIdentifier = hash
CNF
openssl req -new -x509 -newkey rsa:3072 -nodes -days 730 -sha256 \
    -config ca.cnf -keyout ca.key -out ca.crt 2>/dev/null

issue_certificate() {
    name=$1
    san=$2
    openssl req -new -newkey rsa:2048 -nodes -sha256 -subj "/CN=$name" \
        -keyout "$name.key" -out "$name.csr" 2>/dev/null
    printf 'basicConstraints=critical,CA:false\nkeyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\nsubjectAltName=%s\n' "$san" > leaf.cnf
    openssl x509 -req -in "$name.csr" -CA ca.crt -CAkey ca.key -CAcreateserial \
        -days 365 -sha256 -extfile leaf.cnf -out "$name.crt" 2>/dev/null
    openssl verify -CAfile ca.crt "$name.crt" >/dev/null
    rm "$name.csr"
    # The containing directory is 0700. Individually mounted files must be readable
    # by the non-root container UIDs. Never mount the directory or commit the keys.
    chmod 644 "$name.key" "$name.crt"
}
issue_certificate academic-api 'DNS:academic-api'
issue_certificate document-processing 'DNS:document-processing'
issue_certificate semantic-analysis 'DNS:semantic-analysis'
issue_certificate frontend 'DNS:localhost,IP:127.0.0.1'
chmod 644 ca.crt
# No CA private key is required at runtime. Regenerate the local certificates as
# a group after expiration, preserving database credentials separately.
rm ca.key ca.cnf leaf.cnf ca.srl
cat > compose.env <<ENV
SGS_DB_NAME=sgs_mvp
SGS_DB_USER=sgs
SGS_DB_PASSWORD=$(openssl rand -hex 32)
SGS_JWT_SECRET=$(openssl rand -hex 32)
SGS_DOCUMENT_API_KEY=$(openssl rand -hex 32)
SGS_SEMANTIC_API_KEY=$(openssl rand -hex 32)
SGS_HTTPS_PORT=8443
# Leave model credentials blank for free, offline startup and workflow checks.
SGS_MODEL_PROVIDER=OpenRouter
SGS_MODEL_LANGUAGE=en
SGS_OPENROUTER_MODEL=
SGS_OPENROUTER_API_KEY=
SGS_OPENROUTER_MAX_TOKENS=8000
SGS_OPENAI_MODEL=
SGS_OPENAI_API_KEY=
SGS_AZURE_OPENAI_MODEL=
SGS_AZURE_OPENAI_API_KEY=
SGS_AZURE_OPENAI_ENDPOINT=

# Atomic grading stays disabled until a model and provider are configured.
SGS_ATOMIC_EVALUATION_ENABLED=false
SGS_ATOMIC_MODEL_PROVIDER=
SGS_ATOMIC_REVIEW_BUDGET=3

# Document processing and optional visual recognition.
SGS_DOCUMENT_OCR_LANGUAGES=eng
SGS_DOCUMENT_DIAGRAM_RECOGNITION_ENABLED=false
SGS_DOCUMENT_VISUAL_RECOGNITION_ENABLED=false
SGS_DOCUMENT_VISUAL_RECOGNITION_LANGUAGE=en
SGS_DOCUMENT_VISUAL_RECOGNITION_MODEL=openai/gpt-4.1-mini
SGS_DOCUMENT_VISUAL_RECOGNITION_PROVIDER=openai
SGS_DOCUMENT_VISUAL_RECOGNITION_MAX_REQUESTS=8
# Leave blank to reuse SGS_OPENROUTER_API_KEY.
SGS_DOCUMENT_VISUAL_RECOGNITION_API_KEY=
# Optional cache path inside the document-processing container in development.
SGS_DOCUMENT_VISUAL_EVIDENCE_CACHE_PATH=
ENV
chmod 600 compose.env
cd "$base"
mv "$staging" "$target"
trap - EXIT HUP INT TERM
printf '%s\n' 'Created deployment/local/compose.env and local TLS certificates.'
