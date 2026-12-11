using System.Text;

namespace SGS.Application.Models.DocumentProcessing;

// Coordinates use the original raster image, origin at the top left.
public sealed record DiagramNode(string Id, string? Label, float? LabelConfidence, ImageBounds Bounds,
    string? IconCandidate = null);

public sealed record DiagramEdge(string From, string To, double LineCoverage);

public sealed record DiagramGraph(IReadOnlyList<DiagramNode> Nodes, IReadOnlyList<DiagramEdge> Edges)
{
    public const string Profile = "gns3-straight-links-v1";

    public string ToMermaid()
    {
        // Stable generated IDs; encode label punctuation so OCR cannot inject Mermaid syntax.
        var builder = new StringBuilder("flowchart LR\n");
        foreach (var node in Nodes)
        {
            string label = string.IsNullOrWhiteSpace(node.Label) ? "Unlabeled node" : node.Label;
            if (node.IconCandidate is not null)
            {
                label += $" ({node.IconCandidate})";
            }

            if (node.Label is not null && node.LabelConfidence is < .6f)
            {
                label += " [uncertain OCR]";
            }

            string safe = string.Concat(label.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '-' or '_'
                ? c.ToString() : $"#{(int)c};"));
            builder.AppendLine($"    {node.Id}[\"{safe}\"]");
        }
        foreach (var edge in Edges)
        {
            builder.AppendLine($"    {edge.From} --- {edge.To}");
        }

        return builder.ToString().TrimEnd();
    }

    public string ToEvidenceText() => "Experimental GNS3 diagram reconstruction (OCR labels may be inaccurate; " +
        "undirected visible links do not prove configuration or connectivity).\n" + ToMermaid();
}
