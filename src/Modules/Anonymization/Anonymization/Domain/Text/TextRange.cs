using System.Diagnostics.CodeAnalysis;

using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Domain.Text;

/// <summary>
/// Представляет непустой полуоткрытый диапазон <c>[Start, End)</c> в глобальных UTF-16-координатах текста документа.
/// </summary>
/// <remarks>
/// Координаты измеряются в UTF-16 code units и отсчитываются от начала логического текста документа.<br/>
/// Начало входит в диапазон, конец не входит; длина всегда положительна, а конец вычисляется как <c>Start + Length</c>.<br/>
/// Это неизменяемая структура-значение: она хранится прямо в <see cref="Finding"/> или массиве и не создаёт<br/>
/// отдельный объект в куче. Равенство выполняется по значению, а get-only свойства нельзя изменить через <c>with</c>.<br/>
/// Значение по умолчанию (<see langword="default"/>) невалидно, потому что имеет нулевую длину. Фабрика <see cref="Create"/><br/>
/// возвращает <c>Result&lt;TextRange, OperationError&gt;</c>: новое значение или <see cref="OperationError"/> с кодом<br/>
/// <see cref="AnonymizationErrorCodes.InvalidRange"/>. Операции <see cref="Contains"/> и <see cref="Overlaps"/> с невалидным<br/>
/// диапазоном возвращают <see langword="false"/>, не выбрасывая исключений.<br/>
/// Диапазон не хранит текст и не знает о конкретном <see cref="SourceText"/>: попадание в окно и границы суррогатных пар<br/>
/// проверяют <see cref="SourceText.ValidateRange(TextRange)"/> и <see cref="SourceText.GetText(TextRange)"/>.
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
    /// <returns>
    /// <c>Result&lt;TextRange, OperationError&gt;</c>: новый неизменяемый диапазон <c>[start, start + length)</c><br/>
    /// или <see cref="OperationError"/> с кодом <see cref="AnonymizationErrorCodes.InvalidRange"/>.
    /// </returns>
    /// <remarks>
    /// Отрицательное начало, неположительная длина или переполнение при вычислении конца возвращаются<br/>
    /// ожидаемым отказом <see cref="OperationError"/>, а не исключением. Проверка переполнения выполняется до сложения.<br/>
    /// Сообщение отказа безопасно и не содержит переданных координат.
    /// </remarks>
    public static Result<TextRange, OperationError> Create(long start, long length)
    {
        // Обе точки входа используют одни правила. Только публичный метод упаковывает успех.
        if (TryCreate(
            start,
            length,
            out TextRange value,
            out OperationError? error))
        {
            return value;
        }

        return error;
    }

    /// <summary>
    /// Проверяет вход и возвращает значение без упаковки для массового создания.
    /// </summary>
    /// <param name="start">Глобальное начало диапазона в единицах UTF-16.</param>
    /// <param name="length">Положительная длина диапазона в единицах UTF-16.</param>
    /// <param name="value">Проверенный диапазон либо значение по умолчанию.</param>
    /// <param name="error">Безопасная причина отказа; null при успехе.</param>
    /// <returns>При успехе заполнено значение, иначе возвращается причина отказа.</returns>
    /// <remarks>
    /// Массовое построение диапазонов в детекторах и рабочем процессе не требует упаковки Result. Create
    /// сохраняет единый union-контракт и вызывает эти же правила.
    /// </remarks>
    public static bool TryCreate(
        long start,
        long length,
        out TextRange value,
        [NotNullWhen(false)] out OperationError? error)
    {
        // Отрицательное начало не может указывать на позицию в тексте документа.
        if (start < 0)
        {
            value = default;

            error = new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Начало диапазона текста не может быть отрицательным.");

            return false;
        }

        // Пустой диапазон не может обозначать находку или заменяемый фрагмент.
        if (length <= 0)
        {
            value = default;

            error = new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Длина диапазона текста должна быть положительной.");

            return false;
        }

        // Проверяем переполнение до сложения, чтобы конец диапазона не стал отрицательным.
        if (length > long.MaxValue - start)
        {
            value = default;

            error = new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Конец диапазона текста выходит за допустимый предел координат.");

            return false;
        }

        // Возвращаем значение, для которого все числовые инварианты уже выполнены.
        error = null;

        value = new TextRange(start, length);

        return true;
    }

    /// <summary>
    /// Проверяет, полностью ли указанный диапазон вложен в текущий.
    /// </summary>
    /// <param name="other">Проверяемый диапазон; значение по умолчанию недопустимо.</param>
    /// <returns>
    /// <see langword="true"/>, если оба диапазона валидны, а <paramref name="other"/> начинается не раньше текущего<br/>
    /// и заканчивается не позже него, включая совпадение диапазонов; иначе <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// Невалидный текущий диапазон или невалидный <paramref name="other"/> (включая <see langword="default"/>) даёт<br/>
    /// <see langword="false"/> без исключения. Соседний диапазон, касающийся границы, не считается вложенным.
    /// </remarks>
    public bool Contains(TextRange other)
    {
        // default-структура имеет нулевую длину; с невалидными операндами не работаем и возвращаем false.
        if (!IsValid() || !other.IsValid())
        {
            return false;
        }

        // Полуоткрытые диапазоны вложены, если их границы не выходят за границы текущего.
        return other.Start >= Start && other.End <= End;
    }

    /// <summary>
    /// Проверяет, имеет ли указанный диапазон хотя бы одну общую позицию с текущим.
    /// </summary>
    /// <param name="other">Проверяемый диапазон; значение по умолчанию недопустимо.</param>
    /// <returns>
    /// <see langword="true"/>, если оба диапазона валидны и пересекаются, включая совпадение и вложенность;<br/>
    /// иначе <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// Невалидный текущий диапазон или невалидный <paramref name="other"/> (включая <see langword="default"/>) даёт<br/>
    /// <see langword="false"/> без исключения. Полуоткрытые диапазоны, идущие встык, не пересекаются:<br/>
    /// конец одного равен началу другого и не входит в него.
    /// </remarks>
    public bool Overlaps(TextRange other)
    {
        // default-структура имеет нулевую длину; с невалидными операндами не работаем и возвращаем false.
        if (!IsValid() || !other.IsValid())
        {
            return false;
        }

        // Пересечение есть, когда начало каждого диапазона строго раньше конца другого.
        return Start < other.End && other.Start < End;
    }

    /// <summary>
    /// Проверяет, пригодно ли значение диапазона для доменных операций.
    /// </summary>
    /// <returns>
    /// <see langword="true"/>, если диапазон инициализирован, имеет положительную длину и не переполняет координату конца;<br/>
    /// иначе <see langword="false"/>.
    /// </returns>
    private bool IsValid()
    {
        // Структура может прийти как default с Length = 0; такие значения нельзя использовать как диапазон.
        return Start >= 0 && Length > 0 && Length <= long.MaxValue - Start;
    }
}
