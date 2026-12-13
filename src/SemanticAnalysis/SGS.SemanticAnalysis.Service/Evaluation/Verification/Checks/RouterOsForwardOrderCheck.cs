using System.Text.RegularExpressions;
using SGS.Evidence;

namespace SemanticAnalysis.Service.Evaluation.Verification.Checks;

// Narrow, opt-in check of adjacent-looking append commands in extracted text.
// A report can contain examples or omitted edits: this is a conflict signal, NOT proof of active runtime state.
public static partial class RouterOsForwardOrderCheck
{
    public const string IssuePrefix = "potential_forward_rule_shadowing:";
    private const int MaximumDistance = 1200;

    [GeneratedRegex("^[ \t]*add[ \t]+chain=forward[ \t]+action=accept(?:[ \t]+comment=\"[^\"\r\n]*\")?[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AcceptPattern();

    [GeneratedRegex("^[ \t]*add[ \t]+chain=forward[ \t]+action=drop(?:[ \t]+comment=\"[^\"\r\n]*\")?[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DropPattern();

    public static string? FindConflict(IReadOnlyList<EvidenceFragment> fragments)
    {
        var accepts = Locate(fragments, AcceptPattern());
        var drops = Locate(fragments, DropPattern());
        foreach (var accept in accepts)
        foreach (var drop in drops)
        {
            if (drop.Offset > accept.Offset && (long)drop.Offset - accept.Offset <= MaximumDistance)
            {
                return $"{IssuePrefix}{accept.Id}:{drop.Id}";
            }
        }
        return null;
    }

    private static (string Id, int Offset)[] Locate(IReadOnlyList<EvidenceFragment> fragments, Regex pattern) =>
        fragments.SelectMany(f => pattern.Matches(f.Text).Select(m => (f.Id, f.StartOffset + m.Index)))
            .OrderBy(x => x.Item2).ToArray();
}
