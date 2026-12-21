using Anonymizer.Anonymization.Domain.Exceptions;

namespace Anonymizer.Anonymization.Domain.Text;

/// <summary>
/// Представляет непустой полуоткрытый диапазон <c>[Start, End)</c> в глобальных UTF-16-координатах текста документа.
/// </summary>
/// <remarks>
/// Координаты измеряются в UTF-16 code units и отсчитываются от начала логического текста документа.<br/>
/// Начало входит в диапазон, конец не входит; длина всегда положительна, а конец вычисляется как <c>Start + Length</c>.<br/>
/// Это неизменяемая структура-значение: она хранится прямо в <see cref="Anonymizer.Anonymization.Domain.Findings.Finding"/> или массиве и не создаёт<br/>
/// отдельный объект в куче. Равенство выполняется по значению, а get-only свойства нельзя изменить через <c>with</c>.<br/>
/// Значение по умолчанию (<see langword="default"/>) невалидно, потому что имеет нулевую длину. Фабрика <see cref="Create"/><br/>
/// такое значение не создаёт, а публичные операции проверяют длину и отклоняют невалидный диапазон кодом<br/>
/// <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.<br/>
/// Диапазон не хранит текст и не знает о конкретном <see cref="SourceText"/>: попадание в окно и границы суррогатных пар<br/>
/// проверяет <see cref="SourceText.GetText(TextRange)"/>.
/// </remarks>
public readonly record struct TextRange
{
    /// <summary>
    /// Возвращает начало диапазона в UTF-16-координатах документа; позиция входит в диапазон.
    /// </summary>
    public long Start { get; }

    /// <summary>
    /// Возвращает длину диапазона в UTF-16 code units; для валидного значения всегда больше нуля.
    /// </summary>
    public long Length { get; }

    /// <summary>
    /// Возвращает конец диапазона, не входящий в него; для валидного значения равен <c>Start + Length</c>.
    /// </summary>
    public long End => Start + Length;

    /// <summary>
    /// Создаёт диапазон с уже проверенными началом и длиной.
    /// </summary>
    /// <param name="start">Проверенное неотрицательное начало диапазона.</param>
    /// <param name="length">Проверенная положительная длина диапазона.</param>
    private TextRange(long start, long length)
    {
        // Конструктор закрыт: снаружи валидный диапазон создаётся только фабричным методом, проверяющим инварианты.
        Start = start;
        Length = length;
    }

    /// <summary>
    /// Создаёт непустой полуоткрытый диапазон по началу и длине.
    /// </summary>
    /// <param name="start">Неотрицательное начало диапазона в UTF-16-координатах документа.</param>
    /// <param name="length">Положительная длина диапазона в UTF-16 code units.</param>
    /// <returns>Новый неизменяемый диапазон <c>[start, start + length)</c>.</returns>
    /// <exception cref="AnonymizationDomainException">
    /// Начало отрицательно, длина не положительна или вычисление конца выходит за пределы <see cref="long"/>.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.
    /// </exception>
    public static TextRange Create(long start, long length)
    {
        // Отрицательное начало не может указывать на позицию в тексте документа.
        if (start < 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Начало диапазона текста не может быть отрицательным.");
        }

        // Пустой диапазон не может обозначать находку или заменяемый фрагмент.
        if (length <= 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Длина диапазона текста должна быть положительной.");
        }

        // Проверяем переполнение до сложения, чтобы конец диапазона не стал отрицательным.
        if (length > long.MaxValue - start)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Конец диапазона текста выходит за допустимый предел координат.");
        }

        // Возвращаем значение, для которого все числовые инварианты уже выполнены.
        return new TextRange(start, length);
    }

    /// <summary>
    /// Проверяет, полностью ли указанный диапазон вложен в текущий.
    /// </summary>
    /// <param name="other">Проверяемый диапазон; значение по умолчанию недопустимо.</param>
    /// <returns>
    /// <see langword="true"/>, если <paramref name="other"/> начинается не раньше текущего и заканчивается не позже него,<br/>
    /// включая совпадение диапазонов; иначе <see langword="false"/>.
    /// </returns>
    /// <exception cref="AnonymizationDomainException">
    /// Текущий диапазон или <paramref name="other"/> не инициализирован либо имеет недопустимые координаты.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.
    /// </exception>
    /// <remarks>
    /// Соседний диапазон, касающийся границы, не считается вложенным.
    /// </remarks>
    public bool Contains(TextRange other)
    {
        // default-структура имеет нулевую длину; проверяем оба операнда, чтобы не работать с невалидным значением.
        EnsureValid();
        other.EnsureValid();

        // Полуоткрытые диапазоны вложены, если их границы не выходят за границы текущего.
        return other.Start >= Start && other.End <= End;
    }

    /// <summary>
    /// Проверяет, имеет ли указанный диапазон хотя бы одну общую позицию с текущим.
    /// </summary>
    /// <param name="other">Проверяемый диапазон; значение по умолчанию недопустимо.</param>
    /// <returns>
    /// <see langword="true"/>, если диапазоны пересекаются, включая совпадение и вложенность; иначе <see langword="false"/>.
    /// </returns>
    /// <exception cref="AnonymizationDomainException">
    /// Текущий диапазон или <paramref name="other"/> не инициализирован либо имеет недопустимые координаты.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.
    /// </exception>
    /// <remarks>
    /// Полуоткрытые диапазоны, идущие встык, не пересекаются: конец одного равен началу другого и не входит в него.
    /// </remarks>
    public bool Overlaps(TextRange other)
    {
        // default-структура имеет нулевую длину; проверяем оба операнда до вычисления пересечения.
        EnsureValid();
        other.EnsureValid();

        // Пересечение есть, когда начало каждого диапазона строго раньше конца другого.
        return Start < other.End && other.Start < End;
    }

    /// <summary>
    /// Проверяет, что значение диапазона пригодно для доменных операций.
    /// </summary>
    /// <exception cref="AnonymizationDomainException">
    /// Диапазон не инициализирован (<see langword="default"/>) или имеет недопустимые координаты.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.
    /// </exception>
    private void EnsureValid()
    {
        // Структура может прийти как default с Length = 0; такие значения нельзя использовать как диапазон.
        if (Start < 0 || Length <= 0 || Length > long.MaxValue - Start)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Диапазон текста не инициализирован или имеет недопустимые координаты.");
        }
    }
}
