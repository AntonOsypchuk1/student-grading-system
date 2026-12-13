using SemanticAnalysis.Service.Protos;

namespace SGS.SemanticAnalysis.Client;

/// <summary>Constructs the atomic RPC payload without reference grades or experiment metadata.</summary>
public static class AtomicGradingRequestBuilder
{
    public static AtomicDocumentRequest Create(string question, string documentText, AtomicRubricInput rubric,
        bool partialExtraction, string expectedModel, string expectedProvider, int expectedMaxTokens,
        bool verify = true, bool compactVerificationContext = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentText);
        ArgumentNullException.ThrowIfNull(rubric);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedModel);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedProvider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedMaxTokens);

        return new AtomicDocumentRequest
        {
            Question = question,
            DocumentText = documentText,
            Rubric = rubric.Clone(),
            PartialExtraction = partialExtraction,
            Verify = verify,
            CompactVerificationContext = compactVerificationContext,
            ExpectedModel = expectedModel,
            ExpectedProvider = expectedProvider,
            ExpectedMaxTokens = expectedMaxTokens
        };
    }
}
