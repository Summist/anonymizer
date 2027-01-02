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
public sealed class WorkflowPayload
{
    /// <summary>
    /// Настройки исходного анализа. Отсутствие поля сохраняет поведение старых снимков.
    /// </summary>
    public WorkflowAnalysisOptions? AnalysisOptions { get; set; }

    /// <summary>
    /// Сохраняет Unicode без избыточного экранирования в закрытом зашифрованном снимке.
    /// </summary>
    private static readonly JsonSerializerOptions _serializerOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    /// <summary>
    /// Исходный документ задания.
    /// </summary>
    public required WorkflowDocument Source { get; init; }

    /// <summary>
    /// Секретный ключ аутентификации маркеров задания.
    /// </summary>
    public byte[] Key { get; init; } = RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// Извлечённые текстовые сегменты.
    /// </summary>
    public List<WorkflowSegment> Segments { get; set; } = [];

    /// <summary>
    /// Кандидаты, обнаруженные при анализе.
    /// </summary>
    public List<WorkflowSelection> Findings { get; set; } = [];

    /// <summary>
    /// Сохранённые для экспорта диапазоны.
    /// </summary>
    public List<WorkflowSelection> Selections { get; set; } = [];

    /// <summary>
    /// Признак сохранения пользовательского ревью.
    /// </summary>
    public bool HasReviewed { get; set; }

    /// <summary>
    /// Каталог соответствий маркеров оригинальным значениям.
    /// </summary>
    public List<MarkerEntry> Catalog { get; set; } = [];

    /// <summary>
    /// Последний завершённый экспорт либо null.
    /// </summary>
    public WorkflowDocument? Exported { get; set; }

    /// <summary>
    /// Файл, ожидающий восстановления, либо null.
    /// </summary>
    public WorkflowDocument? PendingRestore { get; set; }

    /// <summary>
    /// Завершённые восстановленные версии.
    /// </summary>
    public List<WorkflowDocument> Restores { get; set; } = [];

    /// <summary>
    /// Сериализует снимок для последующего шифрования хранилищем.
    /// </summary>
    /// <returns>Байты приватного JSON-снимка для шифрования.</returns>
    public byte[] Serialize()
    {
        return JsonSerializer.SerializeToUtf8Bytes(
            this,
            _serializerOptions);
    }

    /// <summary>
    /// Восстанавливает снимок из расшифрованного содержимого.
    /// </summary>
    /// <param name="data">Расшифрованные байты JSON-снимка.</param>
    /// <returns>Десериализованный снимок.</returns>
    /// <remarks>
    /// Невалидный или отсутствующий снимок отклоняется без раскрытия его содержимого.
    /// </remarks>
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
    /// <param name="job">Сохранённый снимок задания.</param>
    /// <returns>Безопасная сводка задания без исходного текста.</returns>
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
/// <param name="FileName">Имя документа.</param>
/// <param name="Extension">Расширение документа.</param>
/// <param name="Content">Содержимое документа.</param>
public sealed record WorkflowDocument(string FileName, string Extension, byte[] Content)
{
    /// <summary>
    /// Возвращает безопасное диагностическое представление без чувствительного содержимого.
    /// </summary>
    /// <returns>Безопасное диагностическое представление.</returns>
    public override string ToString() => "WorkflowDocument";
}
