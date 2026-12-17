using Microsoft.EntityFrameworkCore;
using SGS.DbContext.Data;

namespace SGS.IntegrationTests.Persistence;

public sealed class MigrationConsistencyTests
{
    [Fact]
    public void PostgreSqlModelMatchesCommittedMigrationSnapshot()
    {
        // Use the real relational provider. This check compares models locally;
        // it does not connect to a database or use deployment credentials.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=sgs_schema_check;Username=unused;Password=unused")
            .Options;
        using var db = new AppDbContext(options);

        var tables = db.Model.GetEntityTypes().Select(entity => entity.GetTableName()).ToHashSet();
        Assert.DoesNotContain("GradingCriteria", tables);
        Assert.DoesNotContain("AnalysisResults", tables);
        Assert.Contains("Grades", tables);
        Assert.Contains("AtomicGradeReviews", tables);
        Assert.Contains("AtomicEvaluationJobs", tables);
        Assert.Contains("AtomicEvaluationBatches", tables);
        Assert.Contains("AtomicRubricVersions", tables);

        Assert.NotEmpty(db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges(),
            "The PostgreSQL model differs from the migration snapshot. Scaffold and review a migration before merging.");
    }
}
