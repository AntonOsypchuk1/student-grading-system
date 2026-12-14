using Microsoft.Extensions.Logging;
using SGS.Application.DTOs;
using SGS.Application.Interfaces;
using SGS.Application.Mappings;
using SGS.Application.Models;
using SGS.Domain.Entities;
using SGS.DbContext.Repositories.UnitOfWork;

namespace SGS.Application.Services.Assignment;

public class AssignmentService(
    IUnitOfWork unitOfWork,
    ILogger<AssignmentService> logger)
    : BaseService(unitOfWork, logger), IAssignmentService
{
    public async Task<Result<AssignmentDto>> CreateAssignmentAsync(CreateAssignmentCommand command,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Creating new assignment with title: {Title}", command.Title);

            try
            {
                var groupIds = ResolveGroups(command.GroupIds, command.GroupId);
                if (groupIds is null || groupIds.Count == 0)
                    return Result<AssignmentDto>.Failure("Select at least one group; use either groupIds or groupId.");

                var groups = await GetSelectedGroupsAsync(command.CourseId, groupIds, cancellationToken);
                if (groups is null)
                    return Result<AssignmentDto>.Failure("Group IDs must be unique, non-empty and belong to the course.");

                var assignment = command.ToEntity();
                assignment.DueDate = DateTime.SpecifyKind(command.DueDate, DateTimeKind.Utc);
                foreach (var link in assignment.AssignmentGroups)
                    link.Group = groups[link.GroupId];

                await UnitOfWork.Assignments.AddAssignmentAsync(assignment, cancellationToken);
                Logger.LogInformation("Successfully created assignment with ID: {AssignmentId}", assignment.Id);
        
                return Result<AssignmentDto>.Success(assignment.ToDto());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error creating assignment with title: {Title}", command.Title);
                return Result<AssignmentDto>.Failure($"Failed to create assignment: {ex.Message}");
            }
        }, cancellationToken);
    }

    public async Task<Result<AssignmentDto>> UpdateAssignmentAsync(UpdateAssignmentCommand command, CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Updating assignment with ID: {AssignmentId}", command.Id);

            try
            {
                var assignment = await UnitOfWork.Assignments.GetByIdAsync(command.Id, cancellationToken);
                if (assignment == null)
                {
                    Logger.LogWarning("Assignment not found with ID: {AssignmentId}", command.Id);
                    return Result<AssignmentDto>.Failure($"Assignment with ID {command.Id} not found.");
                }

                var groupIds = command.GroupIds is null && command.GroupId is null
                    ? assignment.AssignmentGroups.Select(g => g.GroupId).ToArray()
                    : ResolveGroups(command.GroupIds, command.GroupId);
                if (groupIds is null || groupIds.Count == 0)
                    return Result<AssignmentDto>.Failure("Select at least one group; use either groupIds or groupId.");

                var groups = await GetSelectedGroupsAsync(assignment.CourseId, groupIds, cancellationToken);
                if (groups is null)
                    return Result<AssignmentDto>.Failure("Group IDs must be unique, non-empty and belong to the course.");

                var removed = assignment.AssignmentGroups.Where(g => !groups.ContainsKey(g.GroupId)).ToList();
                if (removed.Count > 0 && (await UnitOfWork.Documents
                        .GetDocumentsByAssignmentIdAsync(assignment.Id, cancellationToken)).Any())
                    return Result<AssignmentDto>.Failure("Groups cannot be removed after submissions exist.");

                command.ApplyUpdate(assignment);
                assignment.DueDate = DateTime.SpecifyKind(command.DueDate, DateTimeKind.Utc);
                if (command.GradingCriteria is not null)
                    assignment.GradingCriteria = command.GradingCriteria.Select(GradingCriteriaMapper.ToEntity).ToList();

                // GetByIdAsync returns a tracked aggregate. New/deleted join rows are detected on SaveChanges.
                foreach (var link in removed)
                    assignment.AssignmentGroups.Remove(link);
                var existing = assignment.AssignmentGroups.Select(g => g.GroupId).ToHashSet();
                foreach (var group in groups.Values.Where(g => !existing.Contains(g.Id)))
                    assignment.AssignmentGroups.Add(new AssignmentGroup
                    {
                        AssignmentId = assignment.Id, GroupId = group.Id, Group = group
                    });

                Logger.LogInformation("Successfully updated assignment with ID: {AssignmentId}", command.Id);

                return Result<AssignmentDto>.Success(assignment.ToDto());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error updating assignment with ID: {AssignmentId}", command.Id);
                return Result<AssignmentDto>.Failure($"Failed to update assignment: {ex.Message}");
            }
        }, cancellationToken);
    }

    private static IReadOnlyList<Guid>? ResolveGroups(IReadOnlyList<Guid>? groupIds, Guid? legacyGroupId)
    {
        if (groupIds is not null && legacyGroupId is not null)
            return null;
        return groupIds ?? (legacyGroupId.HasValue ? [legacyGroupId.Value] : []);
    }

    private async Task<Dictionary<Guid, StudentsGroup>?> GetSelectedGroupsAsync(Guid courseId,
        IReadOnlyList<Guid> groupIds, CancellationToken cancellationToken)
    {
        if (groupIds.Any(id => id == Guid.Empty) || groupIds.Distinct().Count() != groupIds.Count)
            return null;

        var course = await UnitOfWork.Courses.GetByIdAsync(courseId, cancellationToken);
        if (course is null)
            return null;

        var selected = course.StudentsGroups.Where(g => groupIds.Contains(g.Id)).ToDictionary(g => g.Id);
        return selected.Count == groupIds.Count ? selected : null;
    }

    public async Task<Result<AssignmentDto?>> GetAssignmentByIdAsync(Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving assignment with ID: {AssignmentId}", assignmentId);

        try
        {
            var assignment = await UnitOfWork.Assignments.GetByIdAsync(assignmentId, cancellationToken);
            if (assignment == null)
            {
                Logger.LogWarning("Assignment not found with ID: {AssignmentId}", assignmentId);
                return Result<AssignmentDto?>.Success(null);
            }
            
            Logger.LogInformation("Successfully retrieved assignment with ID: {AssignmentId}", assignmentId);
            return Result<AssignmentDto?>.Success(assignment.ToDto());
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error retrieving assignment with ID: {AssignmentId}", assignmentId);
            return Result<AssignmentDto?>.Failure($"Failed to retrieve assignment: {ex.Message}");
        }
    }

    public async Task<Result<IEnumerable<AssignmentDto>>> GetAssignmentsByGroupAndCourseAsync(Guid groupId, Guid courseId,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteInTransactionAsync(async () =>
        {
            Logger.LogInformation("Retrieving assignments for group with ID: {GroupId}", groupId);

            try
            {
                var assignments = await UnitOfWork.Assignments
                    .GetByGroupIdAndCourseIdAsync(groupId, courseId, cancellationToken);
                Logger.LogInformation("Successfully retrieved {Count} assignments for group: {GroupId}",
                    assignments.Count(), groupId);

                return Result<IEnumerable<AssignmentDto>>.Success(assignments.Select(AssignmentMapper.ToDto).ToList());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error retrieving assignments for group with ID: {GroupId}", groupId);
                return Result<IEnumerable<AssignmentDto>>.Failure($"Failed to retrieve assignments: {ex.Message}");
            }
        }, cancellationToken);
    }

    public Task<Result<IEnumerable<AssignmentDto>>> GetAssignmentsByCourseAsync(Guid courseId, CancellationToken cancellationToken = default)
    {
    Logger.LogInformation("Retrieving assignments for course with ID: {CourseId}", courseId);

        return ExecuteInTransactionAsync(async () =>
        {
            try
            {
                var assignments = await UnitOfWork.Assignments.GetByCourseIdAsync(courseId, cancellationToken);
                Logger.LogInformation("Successfully retrieved {Count} assignments for course: {CourseId}", 
                    assignments.Count(), courseId);

                return Result<IEnumerable<AssignmentDto>>.Success(assignments.Select(AssignmentMapper.ToDto).ToList());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error retrieving assignments for course with ID: {CourseId}", courseId);
                return Result<IEnumerable<AssignmentDto>>.Failure($"Failed to retrieve assignments: {ex.Message}");
            }
        }, cancellationToken);
    }

    public Task<Result<IEnumerable<AssignmentDto>>> GetAssignmentsByGroupAsync(Guid groupId, CancellationToken cancellationToken = default)
    {
        Logger.LogInformation("Retrieving assignments for group with ID: {GroupId}", groupId);

        return ExecuteInTransactionAsync(async () =>
        {
            try
            {
                var assignments = await UnitOfWork.Assignments.GetByGroupIdAsync(groupId, cancellationToken);
                Logger.LogInformation("Successfully retrieved {Count} assignments for group: {GroupId}", 
                    assignments.Count(), groupId);

                return Result<IEnumerable<AssignmentDto>>.Success(assignments.Select(AssignmentMapper.ToDto).ToList());
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Error retrieving assignments for group with ID: {GroupId}", groupId);
                return Result<IEnumerable<AssignmentDto>>.Failure($"Failed to retrieve assignments: {ex.Message}");
            }
        }, cancellationToken);
    }
}