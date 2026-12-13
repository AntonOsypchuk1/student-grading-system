using SemanticAnalysis.Service.Evaluation.Models;

namespace SemanticAnalysis.Service.Validation;

public sealed record AtomicEvaluationValidationInput(string Question, string DocumentText, AtomicRubric Rubric);
