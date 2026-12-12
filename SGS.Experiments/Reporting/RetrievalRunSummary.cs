using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Models;

namespace SGS.Experiments.Reporting;

// These are per-RPC context estimates, not provider billing tokens. Criterionwise
// grading may transmit the context multiple times within one RPC.
public sealed record RetrievalRunSummary(int Attempts, int RpcCalls, int ReducedContexts, int Fallbacks,
    int NoGrades, int Quotes, int ResolvedQuotes, double? CitationValidity,
    long FullTextEstimatedTokensForSentRequests, long ContextEstimatedTokensForSentRequests,
    double? MeanRetrievalLatencyMs, double? MeanRpcLatencyMs)
{
    public static RetrievalRunSummary Calculate(IReadOnlyList<EvaluationAttempt> attempts)
    {
        var traces = attempts.Select(a => a.Retrieval ?? throw new InvalidDataException("Missing retrieval trace.")).ToArray();
        var sent = traces.Where(t => t.RpcCalls > 0).ToArray();
        var quotes = traces.SelectMany(t => t.Quotes ?? []).ToArray();
        int resolved = quotes.Count(q => q.Citations.Count > 0);
        double[] rpcTimes = attempts.Where(a => a.Retrieval!.RpcCalls > 0 && a.LatencyMs.HasValue)
            .Select(a => a.LatencyMs!.Value).ToArray();
        return new(attempts.Count, traces.Sum(t => t.RpcCalls),
            sent.Count(t => t.EffectiveMode == EvidenceRetrievalModes.Lexical),
            traces.Count(t => t.EffectiveMode == EvidenceRetrievalModes.FullDocument && t.FallbackReason is not null),
            attempts.Count(a => a.Score is null), quotes.Length, resolved,
            quotes.Length == 0 ? null : (double)resolved / quotes.Length,
            sent.Sum(t => (long)t.FullTextEstimatedTokens), sent.Sum(t => (long)t.ContextEstimatedTokens),
            traces.Length == 0 ? null : traces.Average(t => t.RetrievalLatencyMs),
            rpcTimes.Length == 0 ? null : rpcTimes.Average());
    }
}
