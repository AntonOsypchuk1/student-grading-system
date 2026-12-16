# DocumentProcessing service (GE06.3C.3)

Internal gRPC host. Structured extraction is PDF-only for the master's MVP;
DOCX/TXT end-to-end grading validation and structured TXT are deferred. Core's
existing extractors and evidence serialization are unchanged. Academic now uses
this service exclusively. Start with a new database/store or an existing matching
remote-only database and volume. Legacy data migration and Azure storage are
deferred. See `docs/architecture/document-processing-boundary.md` for rollout.

## Run locally

From the repository root, with a .NET 9 SDK and trusted local HTTPS development
certificate (`dotnet dev-certs https --trust`, where supported):

```sh
# Use a private directory, NOT the existing Academic document store.
export DocumentStorage__RootPath="$(mktemp -d)"
# Generate a development-only key and keep it out of Git and shell history.
export Auth__ApiKey="$(openssl rand -hex 32)"
dotnet run --project src/DocumentProcessing/SGS.DocumentProcessing.Service --launch-profile https
```

Default HTTPS endpoint: `https://localhost:7096` (HTTP/2). The DI client accepts
`DocumentProcessingService__Url` (HTTPS) and `DocumentProcessingService__ApiKey`.
Configure the same API key at both ends via environment or secret injection.
Do not disable certificate validation or publish this service to the Internet.
A generated raw gRPC client must supply `x-api-key` on every call and a deadline
no longer than five minutes. The typed client supplies that default when omitted.
The RPC proto is in `../SGS.DocumentProcessing.Contracts/Protos/document_processing.proto`.
The server checks all unary and streaming calls. Academic remains responsible for
end-user authorization; the service key is not a student authorization token.

## Private volume

```text
<absolute DocumentStorage:RootPath>/
  .writer.lock
  staging/<temporary-id>/
  documents/<storage-id>/
    original.bin
    metadata.pb
    snapshots/<snapshot-id>/
      snapshot.pb
      core.json
```

The service derives a stable opaque ID from the caller's upload UUID. Identical
content/name retries return the existing record while it exists; a different
name or content with the same UUID fails. After deletion the UUID can be reused;
there is no permanent tombstone. Use a new UUID for every new logical upload.
Files are written to staging, flushed, then published via same-volume directory
rename. No client-supplied file name becomes a filesystem path. Deletes remove
the entire document/snapshot directory from the visible store via rename;
failed cleanup is retried at startup. A single process owns the volume and one
operation at a time is admitted; busy calls return `ResourceExhausted`. This is
not a distributed storage lock, replication protocol or power-loss durability
claim. Do not mount this volume into another writer; back it up separately.
Original bytes are checked against persisted size and SHA-256 before reads.

Uploads/downloads use 64 KiB data frames, at most 32 MiB in total. Raw storage
accepts safe file names independent of format; structured grading extraction is
PDF-only. `ExtractLegacyText` exposes the unchanged flat extraction manager for
compatibility; other formats remain outside end-to-end validation. Kestrel request body limit is 40 MiB to accommodate normal framing.
RPC receive/send message caps are 128 KiB / 16 MiB. Oversized evidence
is rejected, not truncated. Private Core JSON has a 64 MiB persisted size limit
(checked after serialization); original bytes are stored separately. Core JSON
keeps its existing source, diagram, image metadata and OCR representation but
excludes raw extracted image bytes. Retain originals to re-extract images. The
current native PDF parser is not sandboxed and a compressed PDF can expand in
memory; deploy only for trusted authenticated callers with container resource
limits. Cancellation is cooperative in Core/native calls. There is no total
volume quota or multi-replica support yet.

## Extraction profiles

`Extract` requires explicit Native or OCR. The snapshot key binds the document,
source SHA-256, mode and extraction profile; `GetExtraction` is scoped to the
stored document. The profile includes chunking, OCR settings, diagram flag,
platform/architecture and `DocumentProcessing:ProfileRevision`. Bump the latter
when extraction code, native libraries or trained data change. Restart after
configuration changes. The host reuses the stored projection for a matching
profile, including unreadable results; a new revision permits intentional
re-extraction. `DocumentDiagramRecognition` is off by default. OCR uses local
Tesseract, with languages set by `DocumentOcr:Languages`.

Set `DocumentVisualEvidence:CachePath` to an optional, service-readable JSON file
containing saved interpretations. Each array entry contains a normalized image
`sha256` and a completed visual recognition `result`. The service matches the
normalized image bytes, appends matching evidence after OCR, and uses the cache
fingerprint in the extraction profile. Image matching and enrichment run locally.
Restart the service after changing the cache.

For live visual recognition, set `SGS_DOCUMENT_VISUAL_RECOGNITION_ENABLED=true`
in the Compose environment. The default route is `openai/gpt-4.1-mini` / `openai`;
set `SGS_DOCUMENT_VISUAL_RECOGNITION_MAX_REQUESTS` to 1–12 (default 8).
Provide `SGS_DOCUMENT_VISUAL_RECOGNITION_API_KEY` or reuse `SGS_OPENROUTER_API_KEY`.
For non-Compose execution, use the `DocumentVisualEvidence` settings section and
inject its `ApiKey` securely. Only enable this mode when external processing of
student images is authorized. Native and legacy extraction do not call the model.

The service normalizes images after OCR, uses the existing precision prompt and
per-document approved provider, and stores the resulting snapshot. Duplicate
images share a request within one extraction. Unsupported, failed or over-budget
images remain unconfirmed evidence. Live mode and frozen cache mode are mutually
exclusive. A matching stored snapshot (including a partial or failed visual
recognition) is reused; bump the extraction profile revision for an intentional
fresh attempt. All extraction work remains subject to the five-minute RPC deadline.

The canonical text is produced only by `GradingTextInputBuilder.Build`, with
UTF-8 SHA-256 and explicit extraction status, warnings and source spans. Invalid
chunk provenance is rejected. A failed context has no canonical text/hash; partial
extraction can contain useful evidence. Neither a snapshot nor its hash is a grade.

## Verify without model calls

```sh
dotnet test tests/SGS.DocumentProcessingTests/SGS.DocumentProcessingTests.csproj
dotnet test tests/SGS.ServicesTests/SGS.ServicesTests.csproj
dotnet publish src/DocumentProcessing/SGS.DocumentProcessing.Service -c Release -o /tmp/sgs-document-publish
ls /tmp/sgs-document-publish/tessdata
```

The integration suite covers actual native PDF extraction and snapshot reuse,
streaming transfers, restart, idempotency, limits, auth, unsafe IDs, integrity,
unreadable results and deletion. OCR mode selection is tested with a stub;
The compatibility RPC is also checked against the existing native PDF extractor.
Linux native OCR/OpenCV validation, Docker networking, resource limits,
legacy-file migration and Azure-backed service storage are follow-up work.
