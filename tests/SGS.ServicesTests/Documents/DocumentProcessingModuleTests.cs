using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SGS.DocumentProcessing;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.ServicesTests.Documents;

public sealed class DocumentProcessingModuleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Module_registers_processing_without_application_services(bool diagramsEnabled)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["DocumentDiagramRecognition:Enabled"] = diagramsEnabled.ToString()
            }).Build();
        var services = new ServiceCollection();
        services.AddDocumentProcessing(configuration);
        using var provider = services.BuildServiceProvider();

        var processor = provider.GetRequiredService<IDocumentProcessor>();
        Assert.Same(processor, provider.GetRequiredService<IDocumentProcessor>());
        Assert.IsType<DocumentTextExtractionManager>(provider.GetRequiredService<IDocumentTextExtractionManager>());
        Assert.Collection(provider.GetServices<IDocumentTextExtractor>(),
            extractor => Assert.IsType<PdfDocumentTextExtractor>(extractor),
            extractor => Assert.IsType<DocxDocumentTextExtractor>(extractor),
            extractor => Assert.IsType<TxtDocumentTextExtractor>(extractor));
        Assert.Equal(2, provider.GetServices<IStructuredDocumentTextExtractor>().Count());
        Assert.IsType<StructureAwareChunker>(provider.GetRequiredService<IDocumentChunker>());
        Assert.IsType<TesseractImageOcrProvider>(provider.GetRequiredService<IImageOcrProvider>());
        if (diagramsEnabled)
        {
            Assert.IsType<OpenCvDiagramRecognizer>(provider.GetRequiredService<IDiagramRecognizer>());
        }
        else
        {
            Assert.Null(provider.GetService<IDiagramRecognizer>());
        }

        Assert.DoesNotContain(typeof(DocumentProcessor).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name is "SGS.Application" or "SGS.DbContext" or "SGS.Domain");
    }
}
