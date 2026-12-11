# Document processing

`SGS.DocumentProcessing` is an in-process .NET module for extracting and indexing
submitted documents. It has no dependency on application use cases, persistence,
or semantic-analysis transport.

- **Extraction:** PDF, DOCX and plain-text extraction; physical page and source provenance.
- **Processing:** image extraction, OCR, diagram recognition and structure-aware chunking.
- **Retrieval:** lexical and semantic evidence localization over extracted chunks.
- **Models:** canonical sources, document blocks, chunks, image observations and offsets.

`SGS.Application` owns submission lifecycle, assignment relationships, file storage
and persistence. It registers the processing module through `AddDocumentProcessing`.
`SGS.Experiments` references the module directly and communicates with semantic
analysis through the existing gRPC client. No additional microservice is introduced.

OCR configuration and the output-relative `tessdata` path remain unchanged.
The centrally managed extraction and recognition package versions are preserved.
This refactoring relocates existing algorithms; it does not redefine evidence IDs,
source offsets, retrieval rankings, rubric scoring, risk or verification policy.
