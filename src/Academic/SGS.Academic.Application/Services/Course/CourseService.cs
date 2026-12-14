using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Mappings;
using SGS.Application.Models;
using SGS.Domain.Entities;
using SGS.Domain.Enums;
using SGS.DbContext.Repositories.UnitOfWork;

namespace SGS.Application.Services.Course;

public class CourseService(
    IUnitOfWork unitOfWork,
    ILogger<CourseService> logger)
    : BaseService(unitOfWork, logger), ICourseService
{
    public async Task<Result<CourseDto>> CreateCourseAsync(CreateCourseCommand command, Guid teacherUserId,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Creating course with title: {Title}", command.Title);
            try
            {
                var teacher = await UnitOfWork.Courses.FindTeacherAsync(teacherUserId, cancellationToken);
                if (teacher is null || teacher.UserId != teacherUserId || teacher.User.Role != UserRole.Teacher)
                    return Result<CourseDto>.Failure("Teacher profile not found.");

                var course = command.ToEntity();
                course.Id = Guid.NewGuid();
                course.Teachers.Add(teacher);

                await UnitOfWork.Courses.AddCourseAsync(course, cancellationToken);
                Logger.LogInformation("Successfully created course with ID: {CourseId}", course.Id);

                return Result<CourseDto>.Success(course.ToDto());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error creating course with title: {Title}", command.Title);
                return Result<CourseDto>.Failure($"Failed to create course: {ex.Message}");
            }
        }, cancellationToken);
    }

    public Task<Result<CourseDto?>> UpdateCourseAsync(Guid courseId, Guid teacherUserId, UpdateCourseDto command,
        CancellationToken cancellationToken = default)
    {
        return ExecuteInTransactionAsync(async () =>
        {
            var course = await UnitOfWork.Courses.GetByIdAsync(courseId, cancellationToken);
            if (course is null || !course.Teachers.Any(teacher =>
                    teacher.UserId == teacherUserId && teacher.User.Role == UserRole.Teacher))
            {
                return Result<CourseDto?>.Success(null);
            }

            course.Title = command.Title;
            course.Description = command.Description;
            return Result<CourseDto?>.Success(course.ToDto());
        }, cancellationToken);
    }

    public async Task<Result<IEnumerable<CourseDto>>> GetAllCoursesAsync(CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving all courses");
        try
        {
            var courses = await UnitOfWork.Courses.GetAllAsync(cancellationToken);
            Logger.LogInformation("Successfully retrieved {Count} courses", courses.Count());

            return Result<IEnumerable<CourseDto>>.Success(courses.Select(CourseMapper.ToDto).ToList());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving all courses");
            return Result<IEnumerable<CourseDto>>.Failure($"Failed to retrieve courses: {ex.Message}");
        }
    }

    public async Task<Result<CourseDto?>> GetCourseByIdAsync(Guid courseId, CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving course with ID: {CourseId}", courseId);

        try
        {
            var course = await UnitOfWork.Courses.GetByIdAsync(courseId, cancellationToken);

            if (course == null)
            {
                Logger.LogWarning("Course not found with ID: {CourseId}", courseId);
                return Result<CourseDto?>.Success(null);
            }

            Logger.LogInformation("Successfully retrieved course with ID: {CourseId}", courseId);
            return Result<CourseDto?>.Success(course.ToDto());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving course with ID: {CourseId}", courseId);
            return Result<CourseDto?>.Failure($"Failed to retrieve course: {ex.Message}");
        }
    }

    public async Task<Result<IEnumerable<CourseDto>>> GetCoursesByTeacherAsync(Guid teacherId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving courses for teacher with ID: {TeacherId}", teacherId);

        try
        {
            var courses = await UnitOfWork.Courses.GetByTeacherIdAsync(teacherId, cancellationToken);
            Logger.LogInformation("Successfully retrieved {Count} courses for teacher: {TeacherId}", 
                courses.Count(), teacherId);

            return Result<IEnumerable<CourseDto>>.Success(courses.Select(CourseMapper.ToDto).ToList());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving courses for teacher with ID: {TeacherId}", teacherId);
            return Result<IEnumerable<CourseDto>>.Failure($"Failed to retrieve courses: {ex.Message}");
        }
    }

    public async Task<Result<IEnumerable<CourseDto>>> GetCoursesByStudentAsync(Guid studentId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving courses for student with ID: {StudentId}", studentId);

        try
        {
            var courses = await UnitOfWork.Courses.GetByStudentIdAsync(studentId, cancellationToken);
            Logger.LogInformation("Successfully retrieved {Count} courses for student: {StudentId}", 
                courses.Count(), studentId);

            return Result<IEnumerable<CourseDto>>.Success(courses.Select(CourseMapper.ToDto).ToList());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving courses for student with ID: {StudentId}", studentId);
            return Result<IEnumerable<CourseDto>>.Failure($"Failed to retrieve courses: {ex.Message}");
        }
    }

    public async Task<Result<bool>> AssignTeacherToCourseAsync(Guid teacherId, Guid courseId, CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Assigning teacher {TeacherId} to course {CourseId}", teacherId, courseId);

            try
            {
                var teacher = await UnitOfWork.Courses.FindTeacherAsync(teacherId, cancellationToken);
                if (teacher is null || teacher.User.Role != UserRole.Teacher)
                    return Result<bool>.Failure("Teacher not found.");

                if (await UnitOfWork.Courses.GetByIdAsync(courseId, cancellationToken) is null)
                    return Result<bool>.Failure("Course not found.");

                await UnitOfWork.Courses.AddTeacherToCourseAsync(courseId, teacher.Id, cancellationToken);

                Logger.LogInformation("Successfully assigned teacher {TeacherId} to course {CourseId}", teacherId,
                    courseId);
                return Result<bool>.Success(true);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error assigning teacher {TeacherId} to course {CourseId}", teacherId, courseId);
                return Result<bool>.Failure($"Failed to assign teacher to course: {ex.Message}");
            }
        }, cancellationToken);
    }

    public async Task<Result<bool>> AssignGroupToCourseAsync(Guid groupId, Guid courseId, CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Assigning group {GroupId} to course {CourseId}", groupId, courseId);

            try
            {
                var group = await UnitOfWork.StudentsGroups.GetByIdAsync(groupId, cancellationToken);
                if (group == null)
                {
                    Logger.LogWarning("Group not found with ID: {GroupId}", groupId);
                    return Result<bool>.Failure("Group not found");
                }

                await UnitOfWork.Courses.AddStudentsGroupToCourseAsync(courseId, groupId, cancellationToken);
            
                Logger.LogInformation("Successfully assigned group {GroupId} to course {CourseId}", groupId, courseId);
                return Result<bool>.Success(true);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error assigning group {GroupId} to course {CourseId}", groupId, courseId);
                return Result<bool>.Failure($"Failed to assign group to course: {ex.Message}");
            }

        }, cancellationToken);
    }
}
