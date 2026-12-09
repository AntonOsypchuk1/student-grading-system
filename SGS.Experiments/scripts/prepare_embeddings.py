"""Create local, frozen embeddings; never read reference grades or annotations."""

import argparse
import hashlib
import json
from pathlib import Path
from time import perf_counter

INPUT_FORMAT = "criterion-description-alternatives-chunk-section-text-v1"
MODELS = ("intfloat/multilingual-e5-small", "BAAI/bge-m3")


def query_text(criterion, model):
    parts = [criterion["description"]]
    for concept in criterion["concepts"]:
        parts.extend(concept["alternatives"])
    prefix = "query: " if model.startswith("intfloat/") else ""
    return prefix + "\n".join(parts)


def passage_text(chunk, model):
    section = chunk.get("sectionPath")
    text = chunk["text"]
    if section:
        text = section + "\n" + text
    prefix = "passage: " if model.startswith("intfloat/") else ""
    return prefix + text


def collect_inputs(prepared, model):
    submissions = {item["caseId"]: item for item in prepared["submissions"]}
    if len(submissions) != len(prepared["submissions"]):
        raise ValueError("Duplicate submission case IDs")
    documents = []
    texts = []
    seen = set()
    for rubric in prepared["dataset"]["cases"]:
        case_id = rubric["id"]
        if case_id in seen:
            raise ValueError("Duplicate rubric case ID")
        seen.add(case_id)
        submission = submissions[case_id]
        document = {"caseId": case_id, "chunks": [], "queries": []}
        for chunk in submission["chunks"]:
            document["chunks"].append({"id": chunk["chunkId"]})
            texts.append(passage_text(chunk, model))
        for criterion in rubric["criteria"]:
            document["queries"].append({"id": criterion["id"]})
            texts.append(query_text(criterion, model))
        documents.append(document)
    if seen != set(submissions):
        raise ValueError("Submission IDs do not match rubric IDs")
    return documents, texts


def assign_vectors(documents, vectors):
    position = 0
    for document in documents:
        for entry in document["chunks"] + document["queries"]:
            entry["vector"] = vectors[position].tolist()
            position += 1
    if position != len(vectors):
        raise ValueError("Embedding count mismatch")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("prepared", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--model", choices=MODELS, default=MODELS[0])
    parser.add_argument("--revision", default="main", help="Model revision or commit SHA")
    parser.add_argument("--batch-size", type=int, default=8)
    args = parser.parse_args()
    if args.output.exists():
        parser.error("Output exists; choose a new file to preserve reproducibility")
    if args.batch_size < 1:
        parser.error("Batch size must be positive")

    import torch
    import transformers
    import sentence_transformers
    from huggingface_hub import HfApi
    from sentence_transformers import SentenceTransformer

    prepared_bytes = args.prepared.read_bytes()
    prepared = json.loads(prepared_bytes)
    documents, texts = collect_inputs(prepared, args.model)
    if not texts:
        raise ValueError("No embedding inputs")
    # Only the public model name/revision goes to the Hub, never student text.
    revision = HfApi().model_info(args.model, revision=args.revision).sha
    if not revision:
        raise ValueError("Unable to resolve model revision")
    model = SentenceTransformer(args.model, revision=revision, device="cpu", trust_remote_code=False)
    max_length = model.max_seq_length
    # Fail instead of silently truncating frozen chunks or rubric queries.
    lengths = [len(model.tokenizer(text, truncation=False, add_special_tokens=True)["input_ids"]) for text in texts]
    longest = max(lengths)
    if longest > max_length:
        raise ValueError(f"Input has {longest} tokens; model limit is {max_length}. Use BGE-M3 instead of truncating.")
    started = perf_counter()
    vectors = model.encode(texts, batch_size=args.batch_size, normalize_embeddings=True,
                           convert_to_numpy=True, show_progress_bar=True)
    elapsed_ms = (perf_counter() - started) * 1000
    assign_vectors(documents, vectors)
    snapshot = {
        "preparedSha256": hashlib.sha256(prepared_bytes).hexdigest(),
        "model": args.model,
        "modelRevision": revision,
        "inputFormat": INPUT_FORMAT,
        "dimensions": int(vectors.shape[1]),
        "maxSequenceLength": max_length,
        "maxInputTokens": longest,
        "embeddingLatencyMs": elapsed_ms,
        "backend": f"cpu; torch={torch.__version__}; transformers={transformers.__version__}; sentence-transformers={sentence_transformers.__version__}",
        "documents": documents,
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    serialized = json.dumps(snapshot, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
    with args.output.open("x", encoding="utf-8") as handle:
        handle.write(serialized)
    print(f"Saved {len(texts)} embeddings ({vectors.shape[1]} dimensions), max input {longest}/{max_length} tokens.")


if __name__ == "__main__":
    main()
