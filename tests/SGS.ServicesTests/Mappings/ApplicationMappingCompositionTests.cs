using SGS.Application.DTOs;
using SGS.Application.Mappings;
using SGS.Domain.Entities;
using SGS.Domain.Enums;
using SGS.Domain.Structures.PromptResponses;

namespace SGS.ServicesTests.Mappings;

public class ApplicationMappingCompositionTests
{
    [Fact]
    public void Summary_mapping_preserves_feedback_and_grade_relationship()
    {
        var summary = new GenerateSummaryResponse
        {
            Summary = "Summary",
            Strengths = ["Strength"],
            Improvements = ["Improvement"]
        };
        var grade = new Grade { Id = Guid.NewGuid(), DocumentId = Guid.NewGuid(), GeneratedGrade = 80 };
        var criteria = new List<GradingCriteria>
        {
            new() { Title = "Criterion", Description = "Description", MaxGrade = 100, Weight = 1 }
        };
        var id = Guid.NewGuid();
        var createdAt = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

        var result = summary.ToEntity(id, grade, criteria, createdAt);

        Assert.Equal(id, result.Id);
        Assert.Equal(grade.DocumentId, result.DocumentId);
        Assert.Equal(grade.Id, result.GradeId);
        Assert.Same(grade, result.Grade);
        Assert.Same(criteria, result.Criterias);
        Assert.Equal(summary.Summary, result.GeneratedSummary);
        Assert.Equal(summary.Strengths, result.Strengths);
        Assert.Equal(summary.Improvements, result.AreasForImprovement);
        Assert.Equal(createdAt, result.CreatedAt);
        Assert.False(result.IsApproved);
        Assert.Null(result.Document);
    }

    [Fact]
    public void Analysis_projection_uses_explicit_grade_when_navigation_is_not_loaded()
    {
        var analysis = new AnalysisResults
        {
            Id = Guid.NewGuid(),
            GradeId = Guid.NewGuid(),
            Strengths = ["Strength"],
            AreasForImprovement = ["Improvement"]
        };
        var grade = new Grade { Id = Guid.NewGuid(), GeneratedGrade = 80, EditedGrade = 90 };

        var result = analysis.ToDto(grade);

        Assert.Equal(grade.Id, result.GradeId);
        Assert.Equal(80, result.Grade!.GeneratedGrade);
        Assert.Equal(90, result.Grade.EditedGrade);
        Assert.Equal(analysis.Strengths, result.Strengths);
        Assert.NotSame(analysis.Strengths, result.Strengths);
        Assert.Null(analysis.Grade);
    }

    [Fact]
    public void Grading_projection_preserves_missing_submission_and_grade_values()
    {
        var student = new Student
        {
            Id = Guid.NewGuid(),
            User = new User { FullName = "Student" }
        };
        var assignmentId = Guid.NewGuid();
        var fallbackId = Guid.NewGuid();

        var result = student.ToGradingResult(assignmentId, null, null, fallbackId);

        Assert.Equal(fallbackId, result.Id);
        Assert.Equal(assignmentId, result.AssignmentId);
        Assert.Equal(student.Id, result.StudentId);
        Assert.Equal("Student", result.StudentName);
        Assert.Equal(Guid.Empty, result.DocumentId);
        Assert.Null(result.GeneratedGrade);
        Assert.Null(result.EditedGrade);
        Assert.Null(result.IsFinalized);
        Assert.Null(result.SubmissionDate);

        var document = new Document { Id = Guid.NewGuid(), UploadedAt = DateTime.UtcNow };
        var grade = new Grade { Id = Guid.NewGuid(), GeneratedGrade = 80, EditedGrade = 85, IsFinalized = true };
        result = student.ToGradingResult(assignmentId, document, grade, grade.Id);
        Assert.Equal(grade.Id, result.Id);
        Assert.Equal(document.Id, result.DocumentId);
        Assert.Equal(document.UploadedAt, result.SubmissionDate);
        Assert.Equal(80, result.GeneratedGrade);
        Assert.Equal(85, result.EditedGrade);
        Assert.True(result.IsFinalized);
    }

    [Fact]
    public void Registration_mapping_does_not_assign_identity_credentials_or_role()
    {
        var command = new RegisterUserCommand
        {
            Login = "login", FullName = "Test User", Email = "user@example.com", Password = "secret", Role = "Admin"
        };

        var user = command.ToEntity();

        Assert.Equal(command.Login, user.Login);
        Assert.Equal(command.FullName, user.FullName);
        Assert.Equal(command.Email, user.Email);
        Assert.Equal(Guid.Empty, user.Id);
        Assert.Null(user.PasswordHash);
        Assert.Equal(default(UserRole), user.Role);
    }

    [Fact]
    public void Assignment_update_does_not_change_identity_dates_or_navigation_properties()
    {
        var assignment = new Assignment
        {
            Id = Guid.NewGuid(), CourseId = Guid.NewGuid(), DueDate = new DateTime(2026, 12, 12)
        };
        assignment.AssignmentGroups.Add(new AssignmentGroup { GroupId = Guid.NewGuid() });
        var originalId = assignment.Id;
        var originalCourseId = assignment.CourseId;
        var originalDueDate = assignment.DueDate;
        var originalCriteria = assignment.GradingCriteria;
        var originalGroups = assignment.AssignmentGroups;
        var originalGroupId = Assert.Single(originalGroups).GroupId;
        var command = new UpdateAssignmentCommand
        {
            Id = Guid.NewGuid(), GroupId = Guid.NewGuid(), Title = "Updated", Description = "Updated description",
            MaxAttempts = 3, DueDate = originalDueDate.AddDays(1), GradingCriteria = []
        };

        command.ApplyUpdate(assignment);

        Assert.Equal(originalId, assignment.Id);
        Assert.Equal(originalCourseId, assignment.CourseId);
        Assert.Equal(originalDueDate, assignment.DueDate);
        Assert.Same(originalCriteria, assignment.GradingCriteria);
        Assert.Same(originalGroups, assignment.AssignmentGroups);
        Assert.Equal(originalGroupId, Assert.Single(assignment.AssignmentGroups).GroupId);
        Assert.Equal(command.Title, assignment.Title);
        Assert.Equal(command.Description, assignment.Description);
        Assert.Equal(command.MaxAttempts, assignment.MaxAttempts);
    }

    [Fact]
    public void Group_update_clears_nullable_fields_without_replacing_relationships()
    {
        var group = new StudentsGroup
        {
            Id = Guid.NewGuid(), Name = "Original", Description = "Description", Year = 2026,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var id = group.Id;
        var createdAt = group.CreatedAt;
        var updatedAt = group.UpdatedAt;
        var students = group.Students;
        var courses = group.Courses;
        var command = new GroupDto { Id = Guid.NewGuid(), Name = "Updated", Description = null, Year = null };

        command.ApplyUpdate(group);

        Assert.Equal(id, group.Id);
        Assert.Equal(createdAt, group.CreatedAt);
        Assert.Equal(updatedAt, group.UpdatedAt);
        Assert.Same(students, group.Students);
        Assert.Same(courses, group.Courses);
        Assert.Equal(command.Name, group.Name);
        Assert.Null(group.Description);
        Assert.Null(group.Year);
    }
}
