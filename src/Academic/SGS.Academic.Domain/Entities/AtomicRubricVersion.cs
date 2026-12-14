namespace SGS.Domain.Entities;

/// <summary>An explicitly published, immutable grading definition for one assignment.</summary>
public sealed class AtomicRubricVersion
{
    public const string CurrentDefinitionFormat = "atomic-rubric-authoring-v1";

    private AtomicRubricVersion()
    {
    }

    public AtomicRubricVersion(Guid assignmentId, Guid publishedByUserId, string definitionJson,
        string definitionSha256, Guid? publicationId = null)
    {
        Id = publicationId ?? Guid.NewGuid();
        AssignmentId = assignmentId;
        PublishedByUserId = publishedByUserId;
        PublishedAtUtc = DateTime.UtcNow;
        DefinitionFormat = CurrentDefinitionFormat;
        DefinitionJson = definitionJson;
        DefinitionSha256 = definitionSha256;
    }

    public Guid Id { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid PublishedByUserId { get; private set; }
    public DateTime PublishedAtUtc { get; private set; }
    public string DefinitionFormat { get; private set; } = null!;
    public string DefinitionJson { get; private set; } = null!;
    public string DefinitionSha256 { get; private set; } = null!;
}
