# Story 05.1 — Atomic rubric and deterministic scoring

Implements the first step of the adaptive evidence verification research specification. Based on main `bbe197398f594e17f2dc96ba11bd87b65d532b97`.

## Placement and scope

The atomic rubric, evidence judgment and score models live in `SemanticAnalysis.Service/Evaluation/Models`, with `AtomicRubricScorer` in `Evaluation/Scoring`. Tests live in `SGS.SemanticAnalysisTests`. This supersedes the initial placement proposal in `THESIS_STORY05_ADAPTIVE_VERIFICATION.md` (which suggested `SGS.Grading`). Keep `SGS.Grading` and all current strategies unchanged as baselines; broader architectural cleanup is a separate story. No new projects, dependencies, transport, prompt, gRPC changes or paid calls in this step.

## Contract

- `AtomicRubric` holds the assignment ID, version, submission maximum, ordered criteria and a SHA-256 of its locked content (`atomic-rubric-v1` fixed JSON projection). Its collections are defensive copies. The hash identifies content; it is not a teacher signature or evidence of approval. Order is part of the fingerprint. When loading a saved rubric, compare its recomputed fingerprint with the separately approved expected hash.
- `AtomicRubricCriterion` holds a criterion ID, maximum, relative weight and scoring items. Each `AtomicRubricItem` has a globally unique ID, positive points, requirement, evidence rule, optional critical flag and optional distinct-evidence group. Criteria have unique IDs and finite positive maxima/weights; item points must sum to the criterion maximum within relative floating-point tolerance.
- `AtomicEvidence` holds an item ID, state, request-local evidence IDs and explanation. The judge does not assign a score. Supported and contradicted judgments need at least one valid evidence ID. Insufficient evidence may have none. Missing, duplicate, unknown or malformed judgments reject the entire scoring attempt; the future pipeline must handle this as an abstention, not a zero grade.
- `AtomicRubricScorer` maps a supported item to its effective points: `submissionMax * (criterionWeight / totalWeight) * (itemPoints / criterionMax)`. Contradicted items receive no points. Insufficient evidence contributes unresolved credit. Candidate + unresolved credit gives a conditional upper score, assuming the other judgments are correct; it is not a statistical bound.
- Opt-in distinct-evidence groups reject exact fragment-ID reuse across supported items by treating all implicated items as unresolved and retaining the original judgments. This is intentionally conservative: it does not choose a winning item or prove that different IDs describe distinct events. Do not use a distinctness group for requirements that legitimately share evidence.
- All v1 results require review. A zero candidate with unresolved credit is not an automatic failing grade; no calibrated risk probability exists yet.

## Verification and limitations

`dotnet test SGS.SemanticAnalysisTests --filter 'FullyQualifiedName~AtomicRubric'`

The fixture judgments simulate labels for pure scoring tests, not model predictions or independently verified grades. A valid reference proves location, not semantic entailment. Distinctness is limited to exact IDs, not duplicate images, OCR aliases or distinct real-world entities. Alternative solutions and dependencies must currently be expressed in the locked requirements/evidence rules; no dependency solver or technical rule engine is introduced. RouterOS rubrics for the real dataset need author review and will be added with the provider and experiment integration. No E1/E2 experimental results are claimed by this step.

Next: author the first locked rubric, implement the structured atomic evidence provider and wire an additive evaluation pipeline. Keep the initial judgments for subsequent bounded verification and independent comparison.
