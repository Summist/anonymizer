using System.Globalization;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Адрес ячейки в пределах стандартного листа Excel.
/// </summary>
internal readonly record struct SpreadsheetCellAddress(
    int Column,
    int Row)
{
    /// <summary>
    /// Разбирает адрес A1 без ссылок на другие листы и внешние книги.
    /// </summary>
    internal static SpreadsheetCellAddress Parse(string value)
    {
        if (value.Length is < 2 or > 10)
        {
            throw new InvalidDataException("Некорректный адрес ячейки XLSX.");
        }

        int index = 0;
        int column = 0;

        while (index < value.Length && value[index] is >= 'A' and <= 'Z')
        {
            column = checked(column * 26 + value[index] - 'A' + 1);
            index++;

            if (column > 16_384)
            {
                throw new InvalidDataException("Некорректный адрес ячейки XLSX.");
            }
        }

        if (column == 0 || index == value.Length || value[index] == '0' ||
            !int.TryParse(
                value.AsSpan(index),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int row) ||
            row is < 1 or > 1_048_576)
        {
            throw new InvalidDataException("Некорректный адрес ячейки XLSX.");
        }

        return new SpreadsheetCellAddress(
            column,
            row);
    }

    /// <summary>
    /// Формирует нормализованное обозначение A1.
    /// </summary>
    public override string ToString()
    {
        Span<char> letters = stackalloc char[3];

        int column = Column;
        int position = letters.Length;

        while (column > 0)
        {
            column--;
            letters[--position] = (char)('A' + column % 26);
            column /= 26;
        }

        return letters[position..].ToString() + Row.ToString(CultureInfo.InvariantCulture);
    }
}
