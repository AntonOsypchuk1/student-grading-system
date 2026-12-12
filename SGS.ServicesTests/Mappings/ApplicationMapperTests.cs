using SGS.Application.DTOs;
using SGS.Application.Mappings;
using SGS.Domain.Entities;
using SGS.Domain.Enums;

namespace SGS.ServicesTests.Mappings;

public class ApplicationMapperTests
{
    [Fact]
    public void User_mapping_preserves_identity_and_role()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Test User",
            Email = "user@example.com",
            Role = UserRole.Teacher,
            PasswordHash = "hash"
        };

        var dto = user.ToDto();
        var tokenUser = dto.ToTokenUser();

        Assert.Equal(user.Id, dto.Id);
        Assert.Equal("Teacher", dto.Role);
        Assert.Equal(user.Email, tokenUser.Email);
        Assert.Equal(user.Role, tokenUser.Role);
        Assert.Null(dto.Group);
        Assert.Null(dto.GroupId);
        Assert.Null(dto.Courses);
        Assert.Null(tokenUser.PasswordHash);
    }

    [Fact]
    public void Course_and_group_projections_do_not_traverse_cycles()
    {
        var user = new User { FullName = "Test User", Email = "user@example.com" };
        var teacher = new Teacher { Id = Guid.NewGuid(), User = user };
        var student = new Student { Id = Guid.NewGuid(), User = user };
        var course = new Course { Id = Guid.NewGuid(), Title = "Course", Description = "Description" };
        var group = new StudentsGroup { Id = Guid.NewGuid(), Name = "Group" };
        course.Teachers.Add(teacher);
        course.Teachers.Add(new Teacher());
        teacher.Courses.Add(course);
        course.StudentsGroups.Add(group);
        group.Courses.Add(course);
        group.Students.Add(student);
        student.Group = group;
        student.GroupId = group.Id;

        var courseDto = course.ToDto();
        var groupDto = group.ToDto();
        var studentDto = student.ToDto();

        var teacherDto = Assert.Single(courseDto.Teachers);
        Assert.Equal(teacher.Id, teacherDto.Id);
        Assert.Empty(teacherDto.Courses);
        Assert.Equal(group.Id, Assert.Single(courseDto.StudentsGroups).Id);
        Assert.Equal(student.Id, Assert.Single(groupDto.Students).Id);
        Assert.Null(Assert.Single(groupDto.Students).Group);
        var shallowCourse = Assert.Single(groupDto.Courses);
        Assert.NotSame(course, shallowCourse);
        Assert.Equal(course.Id, shallowCourse.Id);
        Assert.Empty(shallowCourse.Teachers);
        Assert.Empty(shallowCourse.StudentsGroups);
        Assert.Equal(group.Id, studentDto.Group!.Id);
    }

    [Fact]
    public void Assignment_mapping_preserves_existing_creation_and_projection_contract()
    {
        var command = new CreateAssignmentCommand
        {
            CourseId = Guid.NewGuid(),
            GroupId = Guid.NewGuid(),
            Title = "Task",
            Description = "Description",
            MaxAttempts = 2,
            DueDate = new DateTime(2026, 12, 12),
            GradingCriteria = [new CreateGradingCriteriaCommand()]
        };

        var assignment = command.ToEntity();
        var dto = assignment.ToDto();

        Assert.Equal(command.CourseId, dto.CourseId);
        Assert.Equal(command.GroupId, dto.GroupId);
        Assert.Equal(command.DueDate, dto.DueDate);
        Assert.Null(dto.Course);
        Assert.Null(dto.Group);
        Assert.Empty(assignment.GradingCriteria);
        Assert.Empty(dto.GradingCriteria);
    }

    [Fact]
    public void Criterion_mapping_preserves_weights_and_default_values()
    {
        var command = new CreateGradingCriteriaCommand
        {
            AssignmentId = Guid.NewGuid(),
            Title = "Correctness",
            Description = "Correct answer",
            Weight = 0.6,
            MaxGrade = 10
        };
        var dto = command.ToEntity().ToDto();
        Assert.Equal(command.AssignmentId, dto.AssignmentId);
        Assert.Equal(command.Title, dto.Title);
        Assert.Equal(command.Weight, dto.Weight);
        Assert.Equal(command.MaxGrade, dto.MaxGrade);

        var update = new UpdateGradingCriteriaCommand { Id = Guid.NewGuid() };
        var criterion = update.ToEntity();
        Assert.Equal(update.Id, criterion.Id);
        Assert.Equal(0d, criterion.Weight);
        Assert.Equal(0d, criterion.MaxGrade);
    }

    [Fact]
    public void Upload_mapping_leaves_storage_metadata_and_grading_to_the_service()
    {
        var command = new UploadDocumentCommand
        {
            UserId = Guid.NewGuid(),
            AssignmentId = Guid.NewGuid(),
            FileName = "submission.pdf",
            FileContent = [1, 2, 3]
        };

        var document = command.ToEntity();
        Assert.Equal(Guid.Empty, document.Id);
        Assert.Equal(default(DateTime), document.UploadedAt);
        document.FilePath = "submissions/submission.pdf";
        var dto = document.ToDto();
        Assert.Equal(command.UserId, dto.UserId);
        Assert.Equal(command.AssignmentId, dto.AssignmentId);
        Assert.Equal(command.FileName, dto.FileName);
        Assert.Equal(document.FilePath, dto.FilePath);
        Assert.Null(dto.Grade);
        Assert.Null(dto.IsFinalized);
    }

    [Fact]
    public void Analysis_mapping_preserves_optional_grade_and_copies_feedback()
    {
        var analysis = new AnalysisResults { Strengths = ["Good"], AreasForImprovement = ["Improve"] };
        var dto = analysis.ToDto();
        Assert.Null(dto.Grade);
        Assert.Equal(analysis.Strengths, dto.Strengths);
        Assert.NotSame(analysis.Strengths, dto.Strengths);

        analysis.Grade = new Grade { Id = Guid.NewGuid(), GeneratedGrade = 85, EditedGrade = 90, IsFinalized = true };
        analysis.GradeId = analysis.Grade.Id;
        dto = analysis.ToDto();
        Assert.Equal(analysis.GradeId, dto.GradeId);
        Assert.Equal(85, dto.Grade!.GeneratedGrade);
        Assert.Equal(90, dto.Grade.EditedGrade);
        Assert.True(dto.Grade.IsFinalized);
    }
}
