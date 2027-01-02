using System.Globalization;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Anonymizer.Anonymization.Presentation.Endpoints;

/// <summary>
/// Ограничивает размер каждой страницы и однозначно разбирает числовые курсоры ревью.
/// </summary>
internal static class WorkflowReviewQueryReader
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;
    private const int MaxTextLength = 16_384;

    /// <summary>
    /// Разбирает ограниченную страницу кандидатов с необязательным фильтром.
    /// </summary>
    internal static WorkflowReviewFilter? ReadFindings(IQueryCollection query)
    {
        if (!TryReadLong(
                query,
                "cursor",
                0,
                out long? cursor) ||
            !TryReadLong(
                query,
                "limit",
                1,
                out long? limit) ||
            limit > MaxPageSize ||
            !TryReadLong(
                query,
                "segmentIndex",
                0,
                out long? segmentIndex) ||
            !TryReadLong(
                query,
                "category",
                1,
                out long? category) ||
            !TryReadLong(
                query,
                "revision",
                1,
                out long? revision))
        {
            return null;
        }

        string filter = "all";

        if (query.TryGetValue(
            "filter",
            out StringValues filters))
        {
            if (filters.Count != 1 ||
                filters[0] is not ("all" or "selected" or "unselected"))
            {
                return null;
            }

            filter = filters[0]!;
        }

        if (category is long number &&
            (number > int.MaxValue || !Enum.IsDefined((EntityCategory)(int)number)))
        {
            return null;
        }

        return new WorkflowReviewFilter(
            cursor,
            (int)(limit ?? DefaultPageSize),
            filter,
            segmentIndex,
            category is long categoryValue ? (EntityCategory)(int)categoryValue : null,
            revision);
    }

    /// <summary>
    /// Разбирает ограниченную страницу метаданных сегментов.
    /// </summary>
    internal static WorkflowReviewSegmentQuery? ReadSegments(IQueryCollection query)
    {
        if (!TryReadLong(
                query,
                "cursor",
                0,
                out long? cursor) ||
            !TryReadLong(
                query,
                "limit",
                1,
                out long? limit) ||
            limit > MaxPageSize ||
            !TryReadLong(
                query,
                "revision",
                1,
                out long? revision))
        {
            return null;
        }

        return new WorkflowReviewSegmentQuery(
            cursor,
            (int)(limit ?? DefaultPageSize),
            revision);
    }

    /// <summary>
    /// Разбирает текстовое окно без возможности запроса всего документа.
    /// </summary>
    internal static WorkflowReviewTextQuery? ReadText(
        long segmentIndex,
        IQueryCollection query)
    {
        if (segmentIndex < 0 ||
            !TryReadLong(
                query,
                "start",
                0,
                out long? start) ||
            !TryReadLong(
                query,
                "length",
                1,
                out long? length) ||
            length > MaxTextLength ||
            !TryReadLong(
                query,
                "revision",
                1,
                out long? revision))
        {
            return null;
        }

        return new WorkflowReviewTextQuery(
            segmentIndex,
            start ?? 0,
            (int)(length ?? MaxTextLength),
            revision);
    }

    /// <summary>
    /// Отклоняет повторные значения, переполнение и отрицательные числовые параметры.
    /// </summary>
    private static bool TryReadLong(
        IQueryCollection query,
        string name,
        long minimum,
        out long? number)
    {
        number = null;

        if (!query.TryGetValue(
            name,
            out StringValues values))
        {
            return true;
        }

        if (values.Count != 1 ||
            !long.TryParse(
                values[0],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long parsed) ||
            parsed < minimum || parsed == long.MaxValue)
        {
            return false;
        }

        number = parsed;

        return true;
    }
}
