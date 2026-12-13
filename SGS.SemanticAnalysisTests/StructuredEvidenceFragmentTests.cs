using SGS.Evidence;
using SGS.Grading;

namespace SGS.SemanticAnalysisTests;

public sealed class StructuredEvidenceFragmentTests
{
    [Fact]
    public void Long_table_has_row_aligned_fragments_with_one_shared_group_and_exact_offsets()
    {
        string row = "|" + new string('x', 350) + "|+||";
        string table = "[Table 1.1]\n|Field|PK|FK|\n" + row + "\n|Other||+|";
        string document = StructuredEvidenceFormat.Header + "\n\n[PDF page 1]\n\nCaption\n\n" + table + "\n\nConclusion";

        var fragments = EvidenceFragmentCatalog.Create(document);
        var grouped = fragments.Where(fragment => fragment.GroupStartOffset.HasValue).ToArray();

        Assert.Equal(3, grouped.Length);
        int group = document.IndexOf("[Table 1.1]", StringComparison.Ordinal);
        Assert.All(grouped, fragment => Assert.Equal(group, fragment.GroupStartOffset));
        Assert.Equal(row, grouped[1].Text);
        Assert.Equal(table, string.Join("\n", grouped.Select(fragment => fragment.Text)));
        Assert.All(fragments, fragment => Assert.Equal(fragment.Text,
            document.Substring(fragment.StartOffset, fragment.Text.Length)));
        Assert.Equal("[PDF page 1]", fragments[0].Text);
        Assert.Null(fragments[^1].GroupStartOffset);
    }

    [Fact]
    public void Visual_group_survives_blank_lines_and_does_not_consume_following_text()
    {
        string visual = StructuredEvidenceFormat.WrapVisual("First observation\n\nSecond observation", true, "img-000002");
        string document = StructuredEvidenceFormat.Header + "\n\n" + visual + "\n\nAfter";

        var fragments = EvidenceFragmentCatalog.Create(document);
        var grouped = fragments.Where(fragment => fragment.GroupStartOffset.HasValue).ToArray();

        Assert.Equal(2, grouped.Length);
        Assert.Equal(grouped[0].GroupStartOffset, grouped[1].GroupStartOffset);
        Assert.StartsWith("[Diagram img-000002]", grouped[0].Text);
        Assert.EndsWith(StructuredEvidenceFormat.VisualEnd, grouped[1].Text);
        Assert.Equal("After", fragments[^1].Text);
        Assert.Null(fragments[^1].GroupStartOffset);
    }

    [Fact]
    public void Unversioned_text_retains_existing_fragment_ids_and_semantics()
    {
        const string Document = "[Table 1.1]\r\n|Field|PK|\r\n\r\nOther";

        var fragments = EvidenceFragmentCatalog.Create(Document);

        Assert.Equal(2, fragments.Count);
        Assert.Equal("E0001", fragments[0].Id);
        Assert.Equal("[Table 1.1]\r\n|Field|PK|", fragments[0].Text);
        Assert.Equal("E0002", fragments[1].Id);
        Assert.All(fragments, fragment => Assert.Null(fragment.GroupStartOffset));
        Assert.Equal(PageInputContract.Prompt, PageInputContract.PromptFor(Document));
    }
}
