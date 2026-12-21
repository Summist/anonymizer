using Anonymizer.Anonymization.Domain.Exceptions;

namespace Anonymizer.Anonymization.Domain.Text;

/// <summary>
/// Представляет неизменяемое окно текста документа, по которому работают детекторы и находки.
/// </summary>
/// <remarks>
/// Для небольшого документа окно содержит весь текст и начинается с позиции 0; для большого документа<br/>
/// окно является одним из фрагментов, а <see cref="Offset"/> задаёт его глобальную позицию в документе.<br/>
/// Позиции измеряются в UTF-16 code units и являются сквозными для документа: суррогатная пара занимает две позиции,<br/>
/// но границы диапазона не могут проходить внутри неё. Текст не нормализуется и не обрезается.<br/>
/// Экземпляр не является <c>record</c>, чтобы автоматическое текстовое представление не раскрывало содержимое документа.
/// </remarks>
public sealed class SourceText
{
    private readonly string _value;

    /// <summary>
    /// Возвращает исходную строку окна без изменений.
    /// </summary>
    public string Value => _value;

    /// <summary>
    /// Возвращает глобальную позицию первого символа окна в UTF-16-координатах документа; всегда неотрицательна.
    /// </summary>
    public long Offset { get; }

    /// <summary>
    /// Возвращает длину окна в UTF-16 code units.
    /// </summary>
    /// <remarks>
    /// Длина измеряется не в code points и не в графемах: например, эмодзи вне BMP занимает две единицы.
    /// </remarks>
    public long Length => _value.Length;

    /// <summary>
    /// Возвращает глобальную позицию сразу после последнего символа окна; равна <c>Offset + Length</c>.
    /// </summary>
    public long End => Offset + Length;

    /// <summary>
    /// Создаёт окно текста с уже проверенными строкой и смещением.
    /// </summary>
    /// <param name="value">Неизменяемая строка окна.</param>
    /// <param name="offset">Проверенное неотрицательное глобальное смещение окна.</param>
    private SourceText(string value, long offset)
    {
        // Конструктор закрыт: снаружи окно создаётся только фабричным методом, проверяющим инварианты.
        _value = value;
        Offset = offset;
    }

    /// <summary>
    /// Создаёт неизменяемое окно текста без копирования строки.
    /// </summary>
    /// <param name="value">Текст окна; не может быть <see langword="null"/>, пустая строка допустима.</param>
    /// <param name="offset">Глобальная позиция первого символа окна в UTF-16-координатах документа; по умолчанию 0.</param>
    /// <returns>Новое окно текста, хранящее ссылку на исходную строку.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> равен <see langword="null"/>.</exception>
    /// <exception cref="AnonymizationDomainException">
    /// Смещение отрицательно или его сумма с длиной текста выходит за пределы <see cref="long"/>.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.
    /// </exception>
    /// <remarks>
    /// Строки в .NET неизменяемы, поэтому копирование не требуется. Для обычного документа без разбиения на окна<br/>
    /// достаточно значения <paramref name="offset"/> по умолчанию.
    /// </remarks>
    public static SourceText Create(string value, long offset = 0)
    {
        // null — ошибка вызова; пустая строка допустима и создаёт окно нулевой длины.
        ArgumentNullException.ThrowIfNull(value);

        // Окно не может начинаться раньше начала логического текста документа.
        if (offset < 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Начало окна текста не может быть отрицательным.");
        }

        // Проверяем переполнение до сложения, чтобы глобальный конец окна оставался корректной координатой.
        if (offset > long.MaxValue - value.Length)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Конец окна текста выходит за допустимый предел координат.");
        }

        // Строка уже неизменяема, поэтому сохраняем её ссылку без дополнительного копирования.
        return new SourceText(value, offset);
    }

    /// <summary>
    /// Возвращает фрагмент текста по глобальному диапазону, не изменяя окно.
    /// </summary>
    /// <param name="range">Непустой диапазон в глобальных UTF-16-координатах документа; значение по умолчанию недопустимо.</param>
    /// <returns>Копия символов окна, покрытых диапазоном.</returns>
    /// <exception cref="AnonymizationDomainException">
    /// Диапазон не инициализирован (<see langword="default"/>), имеет недопустимые координаты или разрезает<br/>
    /// суррогатную пару (код <see cref="AnonymizationDomainErrorCode.InvalidRange"/>);<br/>
    /// либо диапазон выходит за границы окна (код <see cref="AnonymizationDomainErrorCode.RangeOutOfBounds"/>).
    /// </exception>
    /// <remarks>
    /// Диапазон задаётся в координатах всего документа, а не относительно начала окна.<br/>
    /// Копируется только запрошенный фрагмент; для большого документа не следует без необходимости запрашивать весь текст.<br/>
    /// Сообщение об ошибке содержит только координаты и длину окна, но не его текст.
    /// </remarks>
    public string GetText(TextRange range)
    {
        // default(TextRange) имеет нулевую длину; отклоняем его до проверки границ, чтобы не вернуть пустую строку.
        if (range.Start < 0 || range.Length <= 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Диапазон текста не инициализирован или имеет недопустимые координаты.");
        }

        // Диапазон должен целиком принадлежать окну [Offset, End), иначе текст по нему прочитать нельзя.
        if (range.Start < Offset || range.End > End)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.RangeOutOfBounds,
                $"Диапазон [{range.Start}, {range.End}) выходит за пределы окна текста [{Offset}, {End}).");
        }

        // Переводим глобальные координаты в локальные индексы строки; после проверки границ они помещаются в int.
        int localStart = checked((int)(range.Start - Offset));
        int localEnd = checked((int)(range.End - Offset));

        // Суррогатная пара неделима: диапазон не может начинаться или заканчиваться между её половинами.
        if (!IsCodePointBoundary(localStart) || !IsCodePointBoundary(localEnd))
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Диапазон разрезает суррогатную пару; границы диапазона должны проходить по границам символов Unicode.");
        }

        // Возвращаем только запрошенный фрагмент: исходная строка окна остаётся неизменной.
        return _value.Substring(localStart, localEnd - localStart);
    }

    /// <summary>
    /// Проверяет, проходит ли граница по границе символа Unicode и не разрезает ли суррогатную пару.
    /// </summary>
    /// <param name="index">Локальный индекс границы в строке окна от 0 до длины строки включительно.</param>
    /// <returns>
    /// <see langword="true"/>, если граница допустима; <see langword="false"/>, если она находится между<br/>
    /// высоким и низким суррогатами одной пары.
    /// </returns>
    private bool IsCodePointBoundary(int index)
    {
        // Начало и конец строки всегда являются допустимыми границами, даже для пустого текста.
        if (index <= 0 || index >= _value.Length)
        {
            return true;
        }

        // Граница внутри пары — единственный случай, когда соседние code units образуют один символ Unicode.
        return !char.IsSurrogatePair(_value[index - 1], _value[index]);
    }
}
