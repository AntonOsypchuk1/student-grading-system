using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SGS.Domain.Entities;

namespace SGS.DbContext.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : Microsoft.EntityFrameworkCore.DbContext(options)
{
    public DbSet<User> Users { get; set; }
    public DbSet<Student> Students { get; set; }
    public DbSet<Teacher> Teachers { get; set; }
    public DbSet<StudentsGroup> StudentGroups { get; set; }
    public DbSet<Course> Courses { get; set; }
    public DbSet<Assignment> Assignments { get; set; }
    public DbSet<AssignmentGroup> AssignmentGroups { get; set; }
    public DbSet<Document> Documents { get; set; }
    public DbSet<Grade> Grades { get; set; }
    public DbSet<GradingCriteria> GradingCriteria { get; set; }
    public DbSet<AnalysisResults> AnalysisResults { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<AtomicRubricVersion> AtomicRubricVersions { get; set; }
    public DbSet<AtomicEvaluationJob> AtomicEvaluationJobs { get; set; }
    public DbSet<AtomicGradeReview> AtomicGradeReviews { get; set; }
    public DbSet<AtomicEvaluationBatch> AtomicEvaluationBatches { get; set; }

    public IQueryable<AtomicEvaluationJob> CurrentAtomicEvaluationJobs() =>
        AtomicEvaluationJobs.Where(job => !AtomicEvaluationJobs.Any(next => next.PreviousJobId == job.Id));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Role)
                .HasColumnName("Role")
                .HasConversion<int>()
                .IsRequired();
        });

        modelBuilder.Entity<Student>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.HasOne<StudentsGroup>(s => s.Group)
                .WithMany(g => g.Students)
                .HasForeignKey(s => s.GroupId)
                .IsRequired(false);
        });

        modelBuilder.Entity<Teacher>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.HasMany(t => t.Courses)
                .WithMany(c => c.Teachers)
                .UsingEntity(j => j.ToTable("CourseTeacher"));
        });
        
        modelBuilder.Entity<StudentsGroup>(entity =>
        {
            entity.HasKey(sg => sg.Id);
            entity.HasMany(g => g.Courses)
                .WithMany(c => c.StudentsGroups)
                .UsingEntity(j => j.ToTable("GroupCourse"));
        });

        modelBuilder.Entity<Course>(entity =>
        {
            entity.HasKey(c => c.Id);
            entity.HasMany(c => c.StudentsGroups)
                .WithMany(g => g.Courses)
                .UsingEntity(j => j.ToTable("GroupCourse"));
            entity.HasMany(c => c.Teachers)
                .WithMany(t => t.Courses)
                .UsingEntity(j => j.ToTable("CourseTeacher"));
        });

        modelBuilder.Entity<Assignment>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.HasOne<Course>(a => a.Course)
                .WithMany(c => c.Assignments)
                .HasForeignKey(a => a.CourseId);
        });

        modelBuilder.Entity<AssignmentGroup>(entity =>
        {
            entity.HasKey(g => new { g.AssignmentId, g.GroupId });
            entity.HasOne(g => g.Assignment)
                .WithMany(a => a.AssignmentGroups)
                .HasForeignKey(g => g.AssignmentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(g => g.Group)
                .WithMany()
                .HasForeignKey(g => g.GroupId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Document>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.HasOne<User>(d => d.User)
                .WithMany()
                .HasForeignKey(d => d.UserId);
            entity.HasOne<Assignment>(d => d.Assignment)
                .WithMany(a => a.Documents)
                .HasForeignKey(d => d.AssignmentId);
        });

        modelBuilder.Entity<Grade>(entity =>
        {
            entity.HasKey(g => g.Id);
        });

        modelBuilder.Entity<GradingCriteria>(entity =>
        {
            entity.HasKey(gc => gc.Id);
            entity.HasOne<Assignment>(gc => gc.Assignment)
                .WithMany(a => a.GradingCriteria)
                .HasForeignKey(gc => gc.AssignmentId);
        });

        modelBuilder.Entity<AtomicEvaluationJob>(entity =>
        {
            entity.HasKey(j => j.Id);
            entity.Property(j => j.Status).IsConcurrencyToken();
            entity.Property(j => j.StorageId).HasMaxLength(64).IsRequired();
            entity.Property(j => j.Model).HasMaxLength(200).IsRequired();
            entity.Property(j => j.Provider).HasMaxLength(200).IsRequired();
            entity.Property(j => j.FailureCode).HasMaxLength(100);
            entity.Property(j => j.ExtractionSnapshotId).HasMaxLength(64);
            entity.HasIndex(j => j.DocumentId);
            entity.HasIndex(j => j.DocumentId, "IX_AtomicEvaluationJobs_InitialDocument")
                .IsUnique().HasFilter("\"PreviousJobId\" IS NULL");
            entity.HasIndex(j => j.PreviousJobId).IsUnique();
            entity.HasOne<AtomicEvaluationJob>().WithMany().HasForeignKey(j => j.PreviousJobId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(j => new { j.Status, j.CreatedAtUtc });
            entity.HasOne<Document>().WithMany().HasForeignKey(j => j.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Assignment>().WithMany().HasForeignKey(j => j.AssignmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AtomicRubricVersion>().WithMany().HasForeignKey(j => j.RubricVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(j => j.RequestedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AtomicEvaluationBatch>(entity =>
        {
            entity.HasKey(b => b.Id);
            entity.Property(b => b.Id).ValueGeneratedNever();
            entity.Property(b => b.EntriesJson).IsRequired();
            entity.HasIndex(b => new { b.AssignmentId, b.CreatedAtUtc });
            entity.HasOne<Assignment>().WithMany().HasForeignKey(b => b.AssignmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AtomicRubricVersion>().WithMany().HasForeignKey(b => b.RubricVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(b => b.RequestedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AtomicGradeReview>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.DecisionsJson).IsRequired();
            entity.Property(r => r.Note).HasMaxLength(2000);
            entity.HasIndex(r => r.JobId).IsUnique();
            entity.HasIndex(r => r.GradeId).IsUnique();
            entity.HasOne<AtomicEvaluationJob>().WithMany().HasForeignKey(r => r.JobId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Grade>().WithMany().HasForeignKey(r => r.GradeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(r => r.ReviewedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AtomicRubricVersion>(entity =>
        {
            entity.HasKey(v => v.Id);
            entity.Property(v => v.DefinitionFormat).HasMaxLength(64).IsRequired();
            entity.Property(v => v.DefinitionSha256).HasMaxLength(64).IsRequired();
            entity.Property(v => v.DefinitionJson).IsRequired();
            entity.HasIndex(v => new { v.AssignmentId, v.PublishedAtUtc });
            entity.HasOne<Assignment>().WithMany().HasForeignKey(v => v.AssignmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(v => v.PublishedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AnalysisResults>(entity =>
        {
            entity.HasKey(ar => ar.Id);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(rt => rt.Id);
        });
    }
}