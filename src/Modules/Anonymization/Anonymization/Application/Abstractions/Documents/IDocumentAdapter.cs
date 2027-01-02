using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Извлекает текстовые фрагменты документа и заменяет значения по исходным координатам.
/// </summary>
/// <remarks>
/// Контракт для документов ограниченного размера, уже загруженных в память.
/// Для больших файлов применяется <see cref="IStreamingDocumentAdapter"/>.
/// </remarks>
public interface IDocumentAdapter
{
    /// <summary>
    /// Возвращает текстовые фрагменты в стабильном порядке для данной версии документа.
    /// </summary>
    /// <param name="content">Полное исходное содержимое файла.</param>
    /// <param name="extension">Расширение, определяющее формат исходного документа.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Упорядоченный список фрагментов либо безопасный отказ чтения.</returns>
    /// <remarks>
    /// Неизвестный формат, повреждённое содержимое и превышение ограничений приводят к отказу.
    /// Индексы относятся к неизменённой версии исходного документа.
    /// </remarks>
    Result<IReadOnlyList<DocumentTextSegment>, OperationError> Read(
        byte[] content,
        string extension,
        CancellationToken cancellationToken);

    /// <summary>
    /// Заменяет непересекающиеся диапазоны фрагментов, сохраняя исходный формат документа.
    /// </summary>
    /// <param name="content">Полное исходное содержимое файла той же версии, для которой рассчитаны замены.</param>
    /// <param name="extension">Расширение, определяющее формат исходного документа.</param>
    /// <param name="replacements">Замены в исходных координатах соответствующих фрагментов.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Готовое содержимое документа либо безопасный отказ чтения или записи.</returns>
    /// <remarks>
    /// Проверяются границы диапазонов и пересечения. При отказе результат для публикации не возвращается.
    /// Отмена прерывает операцию, не превращаясь в успешную частичную запись.
    /// </remarks>
    Result<byte[], OperationError> Rewrite(
        byte[] content,
        string extension,
        IReadOnlyList<DocumentReplacement> replacements,
        CancellationToken cancellationToken);
}

/// <summary>
/// Текстовый фрагмент документа со стабильным индексом внутри его версии.
/// </summary>
/// <param name="Index">Индекс фрагмента.</param>
/// <param name="Text">Исходный текст, не предназначенный для журналирования.</param>
/// <remarks>
/// Индекс отсчитывается от нуля и сохраняет порядок фрагментов данной версии; он не является глобальной позицией UTF-16.
/// </remarks>
public sealed record DocumentTextSegment(
    int Index,
    string Text)
{
    /// <summary>
    /// Возвращает безопасное описание координат без содержимого документа.
    /// </summary>
    /// <returns>Диагностическая строка с индексом фрагмента.</returns>
    public override string ToString()
    {
        return $"DocumentTextSegment {{ Index = {Index} }}";
    }
}

/// <summary>
/// Замена диапазона в указанных локальных координатах UTF-16 одного фрагмента.
/// </summary>
/// <param name="SegmentIndex">Индекс фрагмента.</param>
/// <param name="Start">Начало диапазона в единицах UTF-16.</param>
/// <param name="Length">Длина исходного диапазона в единицах UTF-16.</param>
/// <param name="Value">Новое значение, не предназначенное для журналирования.</param>
/// <remarks>
/// Начало и длина относятся к исходному тексту одного фрагмента, до применения каких-либо замен.
/// </remarks>
public sealed record DocumentReplacement(
    int SegmentIndex,
    int Start,
    int Length,
    string Value)
{
    /// <summary>
    /// Возвращает безопасное описание координат без содержимого документа.
    /// </summary>
    /// <returns>Диагностическая строка с индексом фрагмента, началом и длиной диапазона.</returns>
    public override string ToString()
    {
        return $"DocumentReplacement {{ SegmentIndex = {SegmentIndex}, Start = {Start}, Length = {Length} }}";
    }
}
