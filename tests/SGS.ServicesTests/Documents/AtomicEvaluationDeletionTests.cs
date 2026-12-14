using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SGS.Application.Interfaces;
using SGS.Application.Services.Document;
using SGS.DbContext.Repositories.Interfaces;
using SGS.DbContext.Repositories.UnitOfWork;
using SGS.Domain.Entities;

namespace SGS.ServicesTests.Documents;

public sealed class AtomicEvaluationDeletionTests
{
    [Fact]
    public async Task DocumentWithEvaluationIsNotDeletedFromStorage()
    {
        Guid documentId = Guid.NewGuid();
        var documents = new Mock<IDocumentRepository>();
        documents.Setup(x => x.GetByIdAsync(documentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Document { Id = documentId, FilePath = "dp-v1:" + new string('a', 64) });
        documents.Setup(x => x.HasAtomicEvaluationAsync(documentId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.Documents).Returns(documents.Object);
        var storage = new Mock<IFileStorageService>(MockBehavior.Strict);
        var service = new DocumentService(storage.Object, unitOfWork.Object, NullLogger<DocumentService>.Instance);

        var result = await service.DeleteDocumentAsync(documentId);

        Assert.False(result.IsSuccess);
        storage.VerifyNoOtherCalls();
        documents.Verify(x => x.Delete(It.IsAny<Document>()), Times.Never);
        unitOfWork.Verify(x => x.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
