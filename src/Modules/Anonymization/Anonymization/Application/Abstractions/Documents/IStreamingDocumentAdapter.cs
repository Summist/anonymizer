using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Последовательно читает, анализирует и переписывает текстовые фрагменты без загрузки целого файла в память.
/// </summary>
/// <remarks>
/// В отличие от <see cref="IDocumentAdapter"/> использует потоки и выдаёт фрагменты по мере чтения.
/// Вызывающий сценарий организует анализ, хранение находок и публикацию результата. Частично записанный поток не является готовым документом.
/// </remarks>
public interface IStreamingDocumentAdapter
{
    /// <summary>
    /// Передаёт фрагменты в порядке исходного файла. Получатель публикует данные только после успешного результата.
    /// </summary>
    /// <param name="source">Читаемый поток исходного документа.</param>
    /// <param name="extension">Расширение, определяющее формат исходного документа.</param>
    /// <param name="onSegment">Асинхронный получатель каждого фрагмента с его индексом и токеном отмены.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Сводка полностью прочитанного документа либо безопасный отказ чтения.</returns>
    /// <remarks>
    /// Фрагменты передаются последовательно; получатель должен учитывать возможный отказ после выдачи части фрагментов.
    /// Сводка успешного чтения подтверждает окончание разбора, а не публикацию промежуточных результатов.
    /// </remarks>
    Task<Result<DocumentReadSummary, OperationError>> ReadAsync(
        Stream source,
        string extension,
        Func<DocumentTextSegment, CancellationToken, ValueTask> onSegment,
        CancellationToken cancellationToken);

    /// <summary>
    /// Записывает результат в отдельный временный поток, принимая упорядоченные непересекающиеся замены.
    /// </summary>
    /// <param name="source">Читаемый поток исходного документа.</param>
    /// <param name="extension">Расширение, определяющее формат исходного документа.</param>
    /// <param name="destination">Отдельный записываемый поток для результата, отличный от исходного.</param>
    /// <param name="replacements">Асинхронная последовательность замен, упорядоченных по индексу фрагмента и позиции в нём.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Сводка успешно записанного документа либо безопасный отказ чтения или записи.</returns>
    /// <remarks>
    /// Неприменённые, пересекающиеся или выходящие за допустимые границы замены приводят к отказу;
    /// выходной поток при этом нельзя публиковать.
    /// </remarks>
    Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        CancellationToken cancellationToken);

    /// <summary>
    /// Переписывает документ и сообщает количество обработанных фрагментов.
    /// </summary>
    /// <param name="source">Читаемый поток исходного документа.</param>
    /// <param name="extension">Расширение, определяющее формат исходного документа.</param>
    /// <param name="destination">Отдельный записываемый поток для результата, отличный от исходного.</param>
    /// <param name="replacements">Асинхронная последовательность замен, упорядоченных по индексу фрагмента и позиции в нём.</param>
    /// <param name="onProcessedSegment">Асинхронный получатель накопительного числа обработанных фрагментов.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Сводка успешно записанного документа либо безопасный отказ чтения или записи.</returns>
    /// <remarks>
    /// Уведомления о прогрессе отражают обработанные фрагменты, а не статус готовности файла.
    /// Результат разрешено использовать только после успешного завершения вызова.
    /// </remarks>
    Task<Result<DocumentWriteSummary, OperationError>> RewriteAsync(
        Stream source,
        string extension,
        Stream destination,
        IAsyncEnumerable<DocumentReplacement> replacements,
        Func<long, CancellationToken, ValueTask> onProcessedSegment,
        CancellationToken cancellationToken);
}

/// <summary>
/// Количество прочитанных фрагментов и единиц UTF-16 после полного успешного разбора.
/// </summary>
/// <param name="SegmentCount">Количество фрагментов.</param>
/// <param name="TextLength">Общая длина текста в единицах UTF-16.</param>
public sealed record DocumentReadSummary(
    long SegmentCount,
    long TextLength);

/// <summary>
/// Сводка успешной потоковой записи без исходных значений документа.
/// </summary>
/// <param name="SegmentCount">Количество обработанных фрагментов.</param>
/// <param name="ReplacementsApplied">Количество применённых замен.</param>
public sealed record DocumentWriteSummary(
    long SegmentCount,
    long ReplacementsApplied);
