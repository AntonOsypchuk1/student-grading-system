using SGS.Application.DTOs;
using SGS.Application.Services.Grading;
using SGS.Domain.Entities;

namespace SGS.ServicesTests.Grading;

public sealed class AtomicRubricDefinitionTests
{
    [Fact]
    public void PublishedVersionPreservesQuestionAndExactWireRubric()
    {
        var definition = ValidDefinition();
        Guid assignmentId = Guid.NewGuid();
        Guid teacherId = Guid.NewGuid();
        var version = AtomicRubricDefinitionCodec.CreateVersion(assignmentId, teacherId, definition);
        var second = AtomicRubricDefinitionCodec.CreateVersion(assignmentId, teacherId, definition);

        Assert.NotEqual(version.Id, second.Id);
        Assert.Equal(version.DefinitionSha256, second.DefinitionSha256);
        Assert.Equal(teacherId, version.PublishedByUserId);
        Assert.Equal(64, version.DefinitionSha256.Length);
        Assert.Equal(definition.Question, AtomicRubricDefinitionCodec.Read(version).Question);

        var rubric = AtomicRubricDefinitionCodec.ToGrpc(version);
        Assert.Equal(assignmentId.ToString("D"), rubric.AssignmentId);
        Assert.Equal(version.Id.ToString("D"), rubric.Version);
        Assert.Equal(definition.MaxScore, rubric.MaxScore);
        var criterion = Assert.Single(rubric.Criteria);
        Assert.Equal("c1", criterion.Id);
        Assert.Equal(10, criterion.MaxScore);
        Assert.Equal(2, criterion.Weight);
        Assert.Equal(new[] { "i1", "i2" }, criterion.Items.Select(i => i.Id));
        Assert.Equal("Source-specific evidence", criterion.Items[0].EvidenceRule);
        Assert.True(criterion.Items[0].Critical);
        Assert.Equal("distinct-1", criterion.Items[0].DistinctEvidenceGroup);
        Assert.Equal("routeros-forward-shadowing-v1", criterion.Items[0].DeterministicCheck);
        Assert.Equal(string.Empty, criterion.Items[1].DeterministicCheck);
    }

    [Fact]
    public void MissingOrInvalidItemsAreNotInventedOrReweighted()
    {
        var definition = ValidDefinition();
        var criterion = definition.Criteria[0];
        var item = criterion.Items[0];
        AtomicRubricDefinition[] invalid =
        [
            definition with { Question = "" },
            definition with { MaxScore = double.NaN },
            definition with { Criteria = [] },
            definition with { Criteria = [criterion with { Items = [] }] },
            definition with { Criteria = [criterion with { Weight = 0 }] },
            definition with { Criteria = [criterion with { MaxScore = 9 }] },
            definition with { Criteria = [criterion with { Items = [item, item with { Points = 4 }] }] },
            definition with { Criteria = [criterion with { Items = [item with { EvidenceRule = "" }, criterion.Items[1]] }] },
            definition with { Criteria = [criterion with { Items = [item with { DeterministicCheck = "unapproved" }, criterion.Items[1]] }] },
            definition with { Criteria = [criterion, criterion] },
            definition with { Criteria = [criterion, criterion with { Id = "c2" }] }
        ];
        foreach (var candidate in invalid)
        {
            Assert.Throws<ArgumentException>(() => AtomicRubricDefinitionCodec.CreateVersion(Guid.NewGuid(), Guid.NewGuid(), candidate));
        }
    }

    [Fact]
    public void StoredDefinitionIntegrityIsCheckedBeforeMapping()
    {
        var version = AtomicRubricDefinitionCodec.CreateVersion(Guid.NewGuid(), Guid.NewGuid(), ValidDefinition());
        var corrupt = new AtomicRubricVersion(version.AssignmentId, version.PublishedByUserId,
            version.DefinitionJson + " ", version.DefinitionSha256);

        Assert.Throws<InvalidDataException>(() => AtomicRubricDefinitionCodec.ToGrpc(corrupt));
    }

    private static AtomicRubricDefinition ValidDefinition() => new("Explain a design.", 100,
        [new AtomicCriterionDefinition("c1", "Design", 10, 2,
            [new AtomicItemDefinition("i1", 6, "Show the structure", "Source-specific evidence", true,
                "distinct-1", "routeros-forward-shadowing-v1"),
             new AtomicItemDefinition("i2", 4, "Explain the relationships", "Use text or diagram evidence")])]);
}
