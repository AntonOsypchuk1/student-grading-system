using Google.Protobuf;

namespace SGS.Experiments.Models;

public sealed record PageComparisonInput(string Mode, string Text, ByteString Pdf, int PageCount, string? Failure = null);
