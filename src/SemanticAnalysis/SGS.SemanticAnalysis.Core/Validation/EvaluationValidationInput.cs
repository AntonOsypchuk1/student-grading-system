using SemanticAnalysis.Service.Evaluation.Models;

namespace SemanticAnalysis.Service.Validation;

// The selected pipeline supplies its concept requirement; it is not an independent client option.
public sealed record EvaluationValidationInput(EvaluationRequest Request, bool RequireConcepts);
