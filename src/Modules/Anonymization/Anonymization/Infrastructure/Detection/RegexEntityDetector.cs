using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Общая основа локальных детекторов с ограничением времени регулярных выражений.
/// </summary>
internal abstract class RegexEntityDetector : IEntityDetector
{
    /// <summary>
    /// Предельное время одной операции регулярного выражения.
    /// </summary>
    private static readonly TimeSpan _matchTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Возвращает кандидатов в глобальных координатах исходного окна.
    /// </summary>
    public Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        cancellationToken.ThrowIfCancellationRequested();

        var findings = new List<Finding>();

        try
        {
            Detect(
                text,
                findings,
                cancellationToken);
        }
        catch (RegexMatchTimeoutException)
        {
            // Исключение регулярного выражения содержит исходную строку в Input.
            throw new InvalidOperationException("Превышено время поиска кандидатов.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    /// <summary>
    /// Выполняет правила конкретной группы категорий.
    /// </summary>
    protected abstract void Detect(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken);

    /// <summary>
    /// Переводит локальный диапазон совпадения в глобальные координаты документа.
    /// </summary>
    protected static void AddFinding(
        SourceText text,
        List<Finding> findings,
        int start,
        int length,
        EntityCategory category)
    {
        if (!TextRange.TryCreate(
                checked(text.Offset + start),
                length,
                out TextRange range,
                out _) ||
            text.ValidateRangeCore(range) is not null ||
            !Finding.TryCreate(
                range,
                category,
                out Finding finding,
                out _))
        {
            throw new InvalidOperationException("Детектор сформировал некорректную находку.");
        }

        findings.Add(finding);
    }

    /// <summary>
    /// Создаёт регулярное выражение с независимым от культуры сравнением и таймаутом.
    /// </summary>
    protected static Regex CreateRegex(
        string pattern,
        RegexOptions options = RegexOptions.None)
    {
        return new Regex(
            pattern,
            options | RegexOptions.CultureInvariant,
            _matchTimeout);
    }
}
