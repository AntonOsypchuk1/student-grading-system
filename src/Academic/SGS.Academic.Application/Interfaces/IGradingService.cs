using SGS.Application.DTOs;
using SGS.Application.Models;

namespace SGS.Application.Interfaces;

public interface IGradingService
{
    Task<Result<IEnumerable<GradingResultDto>>> GetGradingResultsByAssignmentAsync(Guid assignmentId, 
        CancellationToken cancellationToken = default);
    
    Task<Result<CourseGradingDto>> GetGradingResultsByCourseAndGroupAsync(Guid courseId, Guid groupId, 
        CancellationToken cancellationToken = default);

    Task<Result<CourseGradingDto?>> GetCourseGradebookAsync(Guid courseId, Guid? groupId,
        CancellationToken cancellationToken = default);
}