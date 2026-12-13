using Google.Protobuf;
using SGS.SemanticAnalysis.Client;
using SemanticAnalysis.Service.Protos;
using GrpcService = global::SemanticAnalysis.Service.Protos.SemanticAnalysisService;
using HostService = global::SemanticAnalysis.Service.Services.SemanticAnalysisService;

namespace SGS.SemanticAnalysisTests;

public sealed class SharedContractTests
{
    [Fact]
    public void Client_builder_and_service_share_one_generated_contract_assembly()
    {
        AtomicDocumentRequest request = AtomicGradingRequestBuilder.Create(
            "Question", "Evidence", new AtomicRubricInput(), false,
            "test-model", "test-provider", 4096);

        var assembly = typeof(AtomicDocumentRequest).Assembly;
        Assert.Equal("SGS.SemanticAnalysis.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(AtomicDocumentResponse).Assembly);
        Assert.Same(assembly, typeof(GrpcService.SemanticAnalysisServiceClient).Assembly);
        Assert.Same(assembly, typeof(GrpcService.SemanticAnalysisServiceBase).Assembly);
        Assert.Equal(typeof(GrpcService.SemanticAnalysisServiceBase), typeof(HostService).BaseType);
        Assert.Equal("semanticanalysis.v1.SemanticAnalysisService", GrpcService.Descriptor.FullName);
        Assert.Equal(request, AtomicDocumentRequest.Parser.ParseFrom(request.ToByteArray()));
    }
}
