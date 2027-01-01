namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Прямоугольный диапазон на одном листе Excel.
/// </summary>
internal readonly record struct SpreadsheetRange(
    SpreadsheetCellAddress First,
    SpreadsheetCellAddress Last)
{
    /// <summary>
    /// Число столбцов в диапазоне.
    /// </summary>
    internal int Width => Last.Column - First.Column + 1;

    /// <summary>
    /// Разбирает локальный диапазон A1:B2 с упорядоченными границами.
    /// </summary>
    internal static SpreadsheetRange Parse(string value)
    {
        int separator = value.IndexOf(':');

        if (separator == -1)
        {
            var cell = SpreadsheetCellAddress.Parse(value);

            return new SpreadsheetRange(
                cell,
                cell);
        }

        var first = SpreadsheetCellAddress.Parse(value[..separator]);
        var last = SpreadsheetCellAddress.Parse(value[(separator + 1)..]);

        if (first.Column > last.Column || first.Row > last.Row)
        {
            throw new InvalidDataException("Некорректный диапазон XLSX.");
        }

        return new SpreadsheetRange(
            first,
            last);
    }

    /// <summary>
    /// Проверяет пересечение с другим прямоугольным диапазоном.
    /// </summary>
    internal bool Overlaps(SpreadsheetRange other)
    {
        return First.Column <= other.Last.Column && Last.Column >= other.First.Column &&
               First.Row <= other.Last.Row && Last.Row >= other.First.Row;
    }

    /// <summary>
    /// Формирует обозначение диапазона A1:B2.
    /// </summary>
    public override string ToString()
    {
        return $"{First}:{Last}";
    }
}
