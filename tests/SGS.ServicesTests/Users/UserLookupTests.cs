using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SGS.Application.Services.User;
using SGS.DbContext.Repositories.Interfaces;
using SGS.DbContext.Repositories.UnitOfWork;
using SGS.Domain.Entities;
using SGS.Domain.Enums;

namespace SGS.ServicesTests.Users;

public sealed class UserLookupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingStudentCanBeRetrievedWithOrWithoutGroup(bool hasGroup)
    {
        var user = new User
        {
            Id = Guid.NewGuid(), Email = "student@example.com", Login = "student",
            FullName = "Test Student", Role = UserRole.Student
        };
        var group = hasGroup ? new StudentsGroup { Id = Guid.NewGuid(), Name = "Test group" } : null;
        var users = new Mock<IUserRepository>(MockBehavior.Strict);
        users.Setup(repo => repo.GetByEmailAsync(user.Email, CancellationToken.None)).ReturnsAsync(user);
        var groups = new Mock<IStudentsGroupRepository>(MockBehavior.Strict);
        groups.Setup(repo => repo.GetByStudentIdAsync(user.Id, CancellationToken.None)).ReturnsAsync(group);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.SetupGet(u => u.Users).Returns(users.Object);
        unitOfWork.SetupGet(u => u.StudentsGroups).Returns(groups.Object);

        var service = new UserService(unitOfWork.Object, NullLogger<UserService>.Instance);
        var result = await service.GetUserByEmailAsync(user.Email);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(user.Id, result.Data.Id);
        Assert.Equal(user.Email, result.Data.Email);
        Assert.Equal(group?.Id, result.Data.GroupId);
        users.VerifyAll();
        groups.VerifyAll();
    }

    [Fact]
    public async Task MissingUserStillReturnsNoUser()
    {
        var users = new Mock<IUserRepository>(MockBehavior.Strict);
        users.Setup(repo => repo.GetByEmailAsync("missing@example.com", CancellationToken.None))
            .ReturnsAsync((User?)null);
        var unitOfWork = new Mock<IUnitOfWork>(MockBehavior.Strict);
        unitOfWork.SetupGet(u => u.Users).Returns(users.Object);
        var service = new UserService(unitOfWork.Object, NullLogger<UserService>.Instance);

        var result = await service.GetUserByEmailAsync("missing@example.com");

        Assert.True(result.IsSuccess);
        Assert.Null(result.Data);
        users.VerifyAll();
    }
}
