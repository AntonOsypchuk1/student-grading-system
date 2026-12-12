using SGS.DocumentProcessing.Options;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.Experiments.Configuration;

public sealed class ExperimentSettings
{
    public string DatasetPath { get; set; } = "";
    public string PreparedPath { get; set; } = "";
    public string AtomicRubricPath { get; set; } = "";
    public int MaxModelRequests { get; set; }
    public bool CompactVerificationContext { get; set; }
    public string OutputDirectory { get; set; } = "";
    public string ComparisonSourceDirectory { get; set; } = "";
    public string ComparisonOutputPath { get; set; } = "";
    public string ExtractionMode { get; set; } = "ocr";
    public string ServiceUrl { get; set; } = "";
    public string Pipeline { get; set; } = "";
    public string ModelLabel { get; set; } = "";
    public string ModelProvider { get; set; } = SGS.Grading.PageInputContract.Provider;
    public int ModelMaxTokens { get; set; } = SGS.Grading.PageInputContract.MaxTokens;
    public int Repetitions { get; set; } = 3;
    public string RetrievalMode { get; set; } = EvidenceRetrievalModes.Legacy;
    public int RetrievalTopK { get; set; } = 4;
    public string EmbeddingPath { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 120;
    public int DelayBetweenRequestsMs { get; set; }
    public string? Revision { get; set; }
    public string? ApiKey { get; set; }
    public TesseractOcrOptions Ocr { get; set; } = new();
    public bool EnableDiagramRecognition { get; set; }
    public ChunkingOptions Chunking { get; set; } = new();
}
