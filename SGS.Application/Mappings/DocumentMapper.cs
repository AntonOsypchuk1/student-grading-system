using Riok.Mapperly.Abstractions;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Mappings;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class DocumentMapper
{
    [MapperIgnoreTarget(nameof(DocumentDto.Grade))]
    [MapperIgnoreTarget(nameof(DocumentDto.IsFinalized))]
    public static partial DocumentDto ToDto(this Document source);

    [MapperIgnoreTarget(nameof(Document.Id))]
    [MapperIgnoreTarget(nameof(Document.AttemptNumber))]
    [MapperIgnoreTarget(nameof(Document.FilePath))]
    [MapperIgnoreTarget(nameof(Document.UploadedAt))]
    [MapperIgnoreTarget(nameof(Document.User))]
    [MapperIgnoreTarget(nameof(Document.Assignment))]
    public static partial Document ToEntity(this UploadDocumentCommand source);
}
