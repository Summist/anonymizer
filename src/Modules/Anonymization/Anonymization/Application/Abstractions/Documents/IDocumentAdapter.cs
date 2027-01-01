using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Abstractions.Documents;

/// <summary>
/// Извлекает текстовые фрагменты документа и заменяет значения по исходным координатам.
/// </summary>
public interface IDocumentAdapter
{
    /// <summary>
    /// Возвращает текстовые фрагменты в стабильном порядке для данной версии документа.
    /// </summary>
    Result<IReadOnlyList<DocumentTextSegment>, OperationError> Read(
        byte[] content,
        string extension,
        CancellationToken cancellationToken);

    /// <summary>
    /// Заменяет непересекающиеся диапазоны фрагментов, сохраняя исходный формат документа.
    /// </summary>
    Result<byte[], OperationError> Rewrite(
        byte[] content,
        string extension,
        IReadOnlyList<DocumentReplacement> replacements,
        CancellationToken cancellationToken);
}
