namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Внутренний безопасный отказ проверки последовательности замен.
/// </summary>
internal sealed class StreamingDocumentReplacementException : Exception
{
    internal StreamingDocumentReplacementException()
        : base("Некорректная последовательность замен документа.")
    {
    }
}
