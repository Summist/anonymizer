using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Markers;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Приватный снимок задания, передаваемый хранилищу только для шифрования.
/// </summary>
internal sealed class WorkflowPayload
{
    /// <summary>
    /// Сохраняет Unicode без избыточного экранирования в закрытом зашифрованном снимке.
    /// </summary>
    private static readonly JsonSerializerOptions _serializerOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public required WorkflowDocument Source { get; init; }

    public byte[] Key { get; init; } = RandomNumberGenerator.GetBytes(32);

    public List<WorkflowSegment> Segments { get; set; } = [];

    public List<WorkflowSelection> Findings { get; set; } = [];

    public List<WorkflowSelection> Selections { get; set; } = [];

    public bool HasReviewed { get; set; }

    public List<MarkerEntry> Catalog { get; set; } = [];

    public WorkflowDocument? Exported { get; set; }

    public WorkflowDocument? PendingRestore { get; set; }

    public List<WorkflowDocument> Restores { get; set; } = [];

    /// <summary>
    /// Сериализует снимок для последующего шифрования хранилищем.
    /// </summary>
    public byte[] Serialize()
    {
        return JsonSerializer.SerializeToUtf8Bytes(
            this,
            _serializerOptions);
    }

    /// <summary>
    /// Восстанавливает снимок из расшифрованного содержимого.
    /// </summary>
    public static WorkflowPayload Read(byte[] data)
    {
        try
        {
            return JsonSerializer.Deserialize<WorkflowPayload>(data)
                ?? throw new InvalidOperationException("Снимок задания отсутствует.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Снимок задания не удалось прочитать.");
        }
    }

    /// <summary>
    /// Создаёт безопасное состояние без исходного содержимого.
    /// </summary>
    public static WorkflowJobSummary Summarize(WorkflowJob job)
    {
        return new WorkflowJobSummary(
            job.Id,
            job.Stage,
            job.Progress,
            job.Version,
            job.CreatedAt,
            job.UpdatedAt,
            job.ErrorCode);
    }
}

/// <summary>
/// Приватное содержимое файла в зашифрованном снимке.
/// </summary>
internal sealed record WorkflowDocument(string FileName, string Extension, byte[] Content)
{
    public override string ToString() => "WorkflowDocument";
}
