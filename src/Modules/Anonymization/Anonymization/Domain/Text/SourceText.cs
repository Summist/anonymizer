using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Domain.Text;

/// <summary>
/// Представляет неизменяемое окно текста документа, по которому работают детекторы и находки.
/// </summary>
/// <remarks>
/// Для небольшого документа окно содержит весь текст и начинается с позиции 0; для большого документа<br/>
/// окно является одним из фрагментов, а <see cref="Offset"/> задаёт его глобальную позицию в документе.<br/>
/// Позиции измеряются в UTF-16 code units и являются сквозными для документа: суррогатная пара занимает две позиции,<br/>
/// но границы диапазона не могут проходить внутри неё. Текст не нормализуется и не обрезается.<br/>
/// Создание окна, проверка диапазона и чтение фрагмента возвращают <c>Result&lt;TValue, OperationError&gt;</c><br/>
/// с типизированным отказом, а не выбрасывают доменные исключения. Экземпляр не является <c>record</c>, чтобы<br/>
/// автоматическое текстовое представление не раскрывало содержимое документа.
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
    /// <param name="value">Текст окна или <see langword="null"/>; пустая строка допустима.</param>
    /// <param name="offset">Глобальная позиция первого символа окна в UTF-16-координатах документа; по умолчанию 0.</param>
    /// <returns>
    /// <c>Result&lt;SourceText, OperationError&gt;</c>: новое окно текста, хранящее ссылку на исходную строку,<br/>
    /// или <see cref="OperationError"/> с кодом <see cref="AnonymizationErrorCodes.InvalidText"/> при <see langword="null"/><br/>
    /// и с кодом <see cref="AnonymizationErrorCodes.InvalidRange"/> при недопустимом смещении или переполнении глобального конца.
    /// </returns>
    /// <remarks>
    /// Строки в .NET неизменяемы, поэтому копирование не требуется. Для обычного документа без разбиения на окна<br/>
    /// достаточно значения <paramref name="offset"/> по умолчанию. Невалидные аргументы возвращаются ожидаемым<br/>
    /// отказом <see cref="OperationError"/>, а не исключением. Сообщения отказов безопасны и не содержат переданных строк и координат.
    /// </remarks>
    public static Result<SourceText, OperationError> Create(string? value, long offset = 0)
    {
        // Отсутствующий текст нельзя представить окном; возвращаем типизированный отказ до проверки смещения.
        if (value is null)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidText,
                "Текст окна не может отсутствовать.");
        }

        // Окно не может начинаться раньше начала логического текста документа.
        if (offset < 0)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Смещение окна текста не может быть отрицательным.");
        }

        // Проверяем переполнение до сложения, чтобы глобальный конец окна оставался корректной координатой.
        if (offset > long.MaxValue - value.Length)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Конец окна текста выходит за допустимый предел координат.");
        }

        // Строка уже неизменяема, поэтому сохраняем её ссылку без дополнительного копирования.
        return new SourceText(value, offset);
    }

    /// <summary>
    /// Проверяет, что диапазон целиком принадлежит окну и его границы не разрезают суррогатные пары.
    /// </summary>
    /// <param name="range">Непустой диапазон в глобальных UTF-16-координатах документа; значение по умолчанию недопустимо.</param>
    /// <returns>
    /// <c>Result&lt;TextRange, OperationError&gt;</c>: переданный проверенный диапазон или
    /// <see cref="OperationError"/> с кодом <see cref="AnonymizationErrorCodes.InvalidRange"/>
    /// для <see langword="default"/> и разреза суррогатной пары либо с кодом
    /// <see cref="AnonymizationErrorCodes.RangeOutOfBounds"/> при выходе за границы окна.
    /// </returns>
    /// <remarks>
    /// Метод не создаёт строку и не возвращает текст: он предназначен для проверки диапазонов,<br/>
    /// например координат находок от детекторов, без копирования персональных данных.<br/>
    /// Проверяются те же границы и суррогатные пары, что и в <see cref="GetText(TextRange)"/>.<br/>
    /// Отказ содержит только стабильный код и безопасное сообщение и не содержит текста документа.
    /// </remarks>
    public Result<TextRange, OperationError> ValidateRange(TextRange range)
    {
        // Проверяем диапазон общим правилом, не создавая строку с фрагментом документа.
        OperationError? failure = ValidateRangeCore(range);

        if (failure is not null)
        {
            return failure;
        }

        // Успешный вариант возвращает проверенный диапазон как подтверждение пройденной проверки.
        return range;
    }

    /// <summary>
    /// Возвращает фрагмент текста по глобальному диапазону, не изменяя окно.
    /// </summary>
    /// <param name="range">Непустой диапазон в глобальных UTF-16-координатах документа; значение по умолчанию недопустимо.</param>
    /// <returns>
    /// <c>Result&lt;string, OperationError&gt;</c>: копия символов окна, покрытых диапазоном, или
    /// <see cref="OperationError"/> с кодом <see cref="AnonymizationErrorCodes.InvalidRange"/>
    /// для <see langword="default"/> и разреза суррогатной пары либо с кодом
    /// <see cref="AnonymizationErrorCodes.RangeOutOfBounds"/> при выходе за границы окна.
    /// </returns>
    /// <remarks>
    /// Диапазон задаётся в координатах всего документа, а не относительно начала окна.<br/>
    /// Копируется только запрошенный фрагмент; для большого документа не следует без необходимости запрашивать весь текст.<br/>
    /// Отказ содержит только стабильный код и безопасное сообщение и не содержит текста документа.
    /// </remarks>
    public Result<string, OperationError> GetText(TextRange range)
    {
        // Проверяем границы окна и суррогатные пары до копирования фрагмента.
        OperationError? failure = ValidateRangeCore(range);

        if (failure is not null)
        {
            return failure;
        }

        // Переводим глобальные координаты в локальные индексы строки; после проверки границ они помещаются в int.
        int localStart = checked((int)(range.Start - Offset));
        int localEnd = checked((int)(range.End - Offset));

        // Возвращаем только запрошенный фрагмент: исходная строка окна остаётся неизменной.
        return _value.Substring(localStart, localEnd - localStart);
    }

    /// <summary>
    /// Проверяет диапазон относительно окна и границ суррогатных пар, не копируя текст.
    /// </summary>
    /// <param name="range">Проверяемый диапазон в глобальных UTF-16-координатах документа.</param>
    /// <returns>
    /// <see cref="OperationError"/> с кодом и безопасным сообщением причины, если диапазон недопустим;<br/>
    /// <see langword="null"/>, если диапазон прошёл проверку.
    /// </returns>
    /// <remarks>
    /// Общий помощник для детекторов, проверки диапазона и чтения фрагментов. Сначала проверяются
    /// инварианты диапазона, затем границы окна и суррогатные пары. Null означает успех этого
    /// низкоуровневого метода; ValidateRange возвращает union-результат.
    /// </remarks>
    public OperationError? ValidateRangeCore(TextRange range)
    {
        // Строка гарантирует срок жизни среза на всё время проверки.
        return ValidateRangeCore(_value, Offset, range);
    }

    /// <summary>
    /// Проверяет диапазон в пределах окна с уже проверенным смещением без сохранения ссылки на текст.
    /// </summary>
    /// <param name="text">Непрерывное окно исходного текста.</param>
    /// <param name="offset">Уже проверенное глобальное смещение окна.</param>
    /// <param name="range">Диапазон в глобальных UTF-16-координатах.</param>
    /// <returns>Безопасная ошибка либо null, если диапазон допустим.</returns>
    /// <remarks>
    /// Нормализатор и движки маркеров могут работать непосредственно с окном без создания SourceText.
    /// Вызывающая сторона обязана заранее проверить смещение и переполнение границ окна.
    /// </remarks>
    public static OperationError? ValidateRangeCore(ReadOnlySpan<char> text, long offset, TextRange range)
    {
        // default(TextRange) имеет нулевую длину; отклоняем его до проверки границ, чтобы не вернуть пустую строку.
        if (range.Start < 0 || range.Length <= 0 || range.Length > long.MaxValue - range.Start)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон текста не инициализирован или имеет недопустимые координаты.");
        }

        // Диапазон должен целиком принадлежать окну [Offset, End), иначе текст по нему прочитать нельзя.
        if (range.Start < offset || range.End > offset + text.Length)
        {
            return new OperationError(
                AnonymizationErrorCodes.RangeOutOfBounds,
                "Диапазон выходит за пределы окна текста.");
        }

        // Переводим глобальные координаты в локальные индексы строки; после проверки границ они помещаются в int.
        int localStart = checked((int)(range.Start - offset));
        int localEnd = checked((int)(range.End - offset));

        // Суррогатная пара неделима: диапазон не может начинаться или заканчиваться между её половинами.
        if (!IsCodePointBoundary(text, localStart) || !IsCodePointBoundary(text, localEnd))
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон текста не может разрезать суррогатную пару.");
        }

        // null означает, что диапазон прошёл все проверки; вызывающий код продолжает чтение или возвращает успех.
        return null;
    }

    /// <summary>
    /// Проверяет, проходит ли граница по границе символа Unicode и не разрезает ли суррогатную пару.
    /// </summary>
    /// <param name="text">Проверяемое окно.</param>
    /// <param name="index">Локальный индекс границы в строке окна от 0 до длины строки включительно.</param>
    /// <returns>
    /// <see langword="true"/>, если граница допустима; <see langword="false"/>, если она находится между<br/>
    /// высоким и низким суррогатами одной пары.
    /// </returns>
    private static bool IsCodePointBoundary(ReadOnlySpan<char> text, int index)
    {
        // Начало и конец строки всегда являются допустимыми границами, даже для пустого текста.
        if (index <= 0 || index >= text.Length)
        {
            return true;
        }

        // Граница внутри пары — единственный случай, когда соседние code units образуют один символ Unicode.
        return !char.IsSurrogatePair(text[index - 1], text[index]);
    }
}
