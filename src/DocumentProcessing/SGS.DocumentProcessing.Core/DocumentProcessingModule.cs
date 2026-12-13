using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Services.Extraction;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.DocumentProcessing;

public static class DocumentProcessingModule
{
    public static void AddDocumentProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        
        services.AddSingleton<PdfDocumentTextExtractor>();
        services.AddSingleton<DocxDocumentTextExtractor>();
        
        services.AddSingleton<IDocumentTextExtractor>(sp => sp.GetRequiredService<PdfDocumentTextExtractor>());
        services.AddSingleton<IDocumentTextExtractor>(sp => sp.GetRequiredService<DocxDocumentTextExtractor>());
        services.AddSingleton<IDocumentTextExtractor, TxtDocumentTextExtractor>();
        
        services.AddSingleton<IStructuredDocumentTextExtractor>(sp => sp.GetRequiredService<PdfDocumentTextExtractor>());
        services.AddSingleton<IStructuredDocumentTextExtractor>(sp => sp.GetRequiredService<DocxDocumentTextExtractor>());
        
        services.AddSingleton<IDocumentTextExtractionManager, DocumentTextExtractionManager>();
        services.AddSingleton<ITextTokenEstimator, Utf8TokenEstimator>();
        services.AddSingleton<IDocumentChunker, StructureAwareChunker>();
        services.AddSingleton<IDocumentImageExtractor, DocumentImageExtractor>();
        
        services.AddSingleton<IImageOcrProvider>(_ => new TesseractImageOcrProvider(
            configuration.GetSection("DocumentOcr").Get<TesseractOcrOptions>() ?? new TesseractOcrOptions()));
        
        if (configuration.GetValue<bool>("DocumentDiagramRecognition:Enabled"))
        {
            services.AddSingleton<IDiagramRecognizer, OpenCvDiagramRecognizer>();
        }
        
        services.AddSingleton<IDocumentProcessor, DocumentProcessor>();
    }
}
