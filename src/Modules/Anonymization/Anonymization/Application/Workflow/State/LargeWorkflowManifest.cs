using System.Security.Cryptography;
using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Малый манифест пакетного задания, ссылающийся на неизменяемые артефакты и поколения батчей.
/// </summary>
public sealed class LargeWorkflowManifest
{
    /// <summary>
    /// Настройки исходного анализа. Отсутствие поля сохраняет поведение старых снимков.
    /// </summary>
    public WorkflowAnalysisOptions? AnalysisOptions { get; set; }

    /// <summary>
    /// Версионный префикс пакетного снимка.
    /// </summary>
    private static ReadOnlySpan<byte> Prefix => "ANONBATCH2\n"u8;

    /// <summary>
    /// Идентификатор исходного артефакта.
    /// </summary>
    public required Guid SourceId { get; init; }

    /// <summary>
    /// Имя исходного документа.
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>
    /// Расширение исходного документа.
    /// </summary>
    public required string Extension { get; init; }

    /// <summary>
    /// Секретный ключ аутентификации маркеров задания.
    /// </summary>
    public byte[] Key { get; init; } = RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// Идентификатор опубликованного поколения анализа либо null.
    /// </summary>
    public Guid? AnalysisSetId { get; set; }

    /// <summary>
    /// Ревизия списка кандидатов.
    /// </summary>
    public long Revision { get; set; }

    /// <summary>
    /// Число извлечённых текстовых сегментов.
    /// </summary>
    public long SegmentCount { get; set; }

    /// <summary>
    /// Число автоматически обнаруженных кандидатов.
    /// </summary>
    public long CandidateCount { get; set; }

    /// <summary>
    /// Итоговое число выбранных кандидатов.
    /// </summary>
    public long SelectedCount { get; set; }

    /// <summary>
    /// Глобальный режим выбора по умолчанию.
    /// </summary>
    public string Mode { get; set; } = "all";

    /// <summary>
    /// Эпоха глобальной политики выбора.
    /// </summary>
    public long PolicyEpoch { get; set; }

    /// <summary>
    /// Число исходно выбранных непересекающихся кандидатов по категориям.
    /// </summary>
    public Dictionary<EntityCategory, long> CategoryCounts { get; set; } = [];

    /// <summary>
    /// Общее число автоматически обнаруженных кандидатов по категориям.
    /// </summary>
    public Dictionary<EntityCategory, long> CandidateCountsByCategory { get; set; } = [];

    /// <summary>
    /// Кандидаты, добавленные при ручном ревью.
    /// </summary>
    public List<BatchFinding> ManualFindings { get; set; } = [];

    /// <summary>
    /// Индивидуальные правила выбора ручных кандидатов.
    /// </summary>
    public Dictionary<long, BatchSelectionOverride> ManualOverrides { get; set; } = [];

    /// <summary>
    /// Ограниченный список найденных после подстановки остаточных проблем.
    /// </summary>
    public List<ResidualIssue> ResidualIssues { get; set; } = [];

    /// <summary>
    /// Признак неполноты списка остаточных проблем.
    /// </summary>
    public bool ResidualIssuesTruncated { get; set; }

    /// <summary>
    /// Количество добавленных для повторного ревью кандидатов.
    /// </summary>
    public int ResidualReviewAddedCount { get; set; }

    /// <summary>
    /// Первый стабильный идентификатор кандидата повторного ревью либо null.
    /// </summary>
    public long? ResidualReviewStartId { get; set; }

    /// <summary>
    /// Явные правила выбора отдельных категорий.
    /// </summary>
    public Dictionary<EntityCategory, bool> CategorySelection { get; set; } = [];

    /// <summary>
    /// Эпохи индивидуальных политик выбора категорий.
    /// </summary>
    public Dictionary<EntityCategory, long> CategoryEpoch { get; set; } = [];

    /// <summary>
    /// Изменения количества выбранных кандидатов относительно политики по категориям.
    /// </summary>
    public Dictionary<EntityCategory, long> OverrideDeltas { get; set; } = [];

    /// <summary>
    /// Идентификатор выходного артефакта экспорта либо null.
    /// </summary>
    public Guid? ExportId { get; set; }

    /// <summary>
    /// Идентификатор опубликованного поколения каталога маркеров либо null.
    /// </summary>
    public Guid? CatalogSetId { get; set; }

    /// <summary>
    /// Идентификатор артефакта файла, ожидающего восстановления, либо null.
    /// </summary>
    public Guid? PendingRestoreId { get; set; }

    /// <summary>
    /// Расширение ожидающего восстановления файла либо null.
    /// </summary>
    public string? PendingRestoreExtension { get; set; }

    /// <summary>
    /// Идентификаторы завершённых восстановленных артефактов.
    /// </summary>
    public List<Guid> RestoreIds { get; set; } = [];

    /// <summary>
    /// Идентификаторы входных артефактов восстановления.
    /// </summary>
    public List<Guid> RestoreSourceIds { get; set; } = [];

    /// <summary>
    /// Расширение последнего восстановленного файла либо null.
    /// </summary>
    public string? LastRestoreExtension { get; set; }

    /// <summary>
    /// Идентификатор последней загрузки для восстановления либо null.
    /// </summary>
    public Guid? LastRestoreUploadId { get; set; }

    /// <summary>
    /// Последний сохранённый идентификатор идемпотентной команды ревью либо null.
    /// </summary>
    public Guid? LastRequestId { get; set; }

    /// <summary>
    /// Отпечаток последней команды ревью либо null.
    /// </summary>
    public string? LastRequestHash { get; set; }

    /// <summary>
    /// Различает новый манифест и старый JSON-снимок без миграции содержимого.
    /// </summary>
    /// <param name="payload">Байты сохранённого снимка.</param>
    /// <returns>Признак наличия версионного префикса.</returns>
    public static bool IsLarge(byte[] payload) => payload.AsSpan().StartsWith(Prefix);

    /// <summary>
    /// Читает только короткий манифест пакетного задания.
    /// </summary>
    /// <param name="payload">Байты сохранённого снимка.</param>
    /// <returns>Десериализованный снимок.</returns>
    /// <remarks>
    /// Отклоняет снимок без префикса и размером больше 128 КиБ.
    /// </remarks>
    public static LargeWorkflowManifest Read(byte[] payload)
    {
        if (!IsLarge(payload) || payload.Length > 131_072)
        {
            throw new InvalidDataException("Некорректный манифест пакетного задания.");
        }

        return JsonSerializer.Deserialize<LargeWorkflowManifest>(payload.AsSpan(Prefix.Length))
            ?? throw new InvalidDataException("Отсутствует манифест пакетного задания.");
    }

    /// <summary>
    /// Сериализует ссылки и счётчики, не включая текст и находки.
    /// </summary>
    /// <returns>Байты JSON с версионным префиксом.</returns>
    /// <remarks>
    /// Манифест содержит закрытые метаданные и секретный ключ; не передавайте его в открытое логирование.
    /// </remarks>
    public byte[] Serialize()
    {
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(this);

        return [.. Prefix, .. content];
    }

    /// <summary>
    /// Возвращает текущее состояние глобального выбора.
    /// </summary>
    /// <param name="version">Ожидаемая версия задания.</param>
    /// <returns>Состояние ревью с вычисленными счётчиками.</returns>
    public WorkflowReviewState Review(long version)
    {
        EntityCategory[] categories = Enum.GetValues<EntityCategory>();

        Dictionary<EntityCategory, long> detected = categories.ToDictionary(
            category => category,
            category => CandidateCountsByCategory.GetValueOrDefault(
                category,
                CategoryCounts.GetValueOrDefault(category)) +
                ManualFindings.Count(finding => finding.Category == category));

        Dictionary<EntityCategory, long> selected = categories.ToDictionary(
            category => category,
            category => (IsCategorySelected(category) ? CategoryCounts.GetValueOrDefault(category) : 0) +
                OverrideDeltas.GetValueOrDefault(category));

        return new WorkflowReviewState(
            Revision,
            version,
            CandidateCount + ManualFindings.Count,
            SelectedCount,
            Mode,
            SegmentCount,
            categories.ToDictionary(category => category, IsCategorySelected),
            detected,
            selected);
    }

    /// <summary>
    /// Определяет состояние категории с учётом явного правила выбора.
    /// </summary>
    /// <param name="category">Проверяемая категория.</param>
    /// <returns>Признак выбора категории.</returns>
    public bool IsCategorySelected(EntityCategory category)
    {
        if (CategorySelection.TryGetValue(category, out bool selected))
        {
            return selected;
        }

        return Mode == "all";
    }

    /// <summary>
    /// Возвращает актуальную эпоху политики указанной категории.
    /// </summary>
    /// <param name="category">Проверяемая категория.</param>
    /// <returns>Индивидуальная эпоха категории либо глобальная эпоха.</returns>
    public long GetCategoryEpoch(EntityCategory category) =>
        CategoryEpoch.GetValueOrDefault(category, PolicyEpoch);

    /// <summary>
    /// Пересчитывает суммарное число выбранных кандидатов с учётом изменений.
    /// </summary>
    public void Recount()
    {
        SelectedCount = CategoryCounts.Sum(pair => IsCategorySelected(pair.Key) ? pair.Value : 0)
            + OverrideDeltas.Values.Sum();
    }
}
