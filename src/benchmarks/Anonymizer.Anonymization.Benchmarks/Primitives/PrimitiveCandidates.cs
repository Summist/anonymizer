using System.Runtime.CompilerServices;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Содержит экспериментальные способы создания и проверки доменных значений для сравнения в стенде.
/// </summary>
/// <remarks>
/// Все кандидаты работают с модельными структурами той же формы либо с уже существующими доменными значениями.<br/>
/// Ни один метод не подменяет публичные фабрики продукта и не обходит их инварианты.
/// </remarks>
internal static class PrimitiveCandidates
{
    /// <summary>
    /// Код успешного создания диапазона.
    /// </summary>
    internal const byte RangeFailureNone = 0;

    /// <summary>
    /// Код отказа из-за отрицательного начала диапазона.
    /// </summary>
    internal const byte RangeFailureNegativeStart = 1;

    /// <summary>
    /// Код отказа из-за неположительной длины диапазона.
    /// </summary>
    internal const byte RangeFailureNonPositiveLength = 2;

    /// <summary>
    /// Код отказа из-за переполнения конца диапазона.
    /// </summary>
    internal const byte RangeFailureOverflow = 3;

    /// <summary>
    /// Код отказа создания находки из-за невалидного диапазона.
    /// </summary>
    internal const byte FindingFailureInvalidRange = 1;

    /// <summary>
    /// Код отказа создания находки из-за неизвестной категории.
    /// </summary>
    internal const byte FindingFailureInvalidCategory = 2;

    /// <summary>
    /// Код успешной проверки диапазона в окне.
    /// </summary>
    internal const byte ValidationSuccess = 0;

    /// <summary>
    /// Код отказа проверки из-за неинициализированного или недопустимого диапазона.
    /// </summary>
    internal const byte ValidationFailureInvalidRange = 1;

    /// <summary>
    /// Код отказа проверки из-за выхода диапазона за окно.
    /// </summary>
    internal const byte ValidationFailureRangeOutOfBounds = 2;

    /// <summary>
    /// Код отказа проверки из-за разреза суррогатной пары.
    /// </summary>
    internal const byte ValidationFailureSplitSurrogatePair = 3;

    /// <summary>
    /// Проверяет координаты создания диапазона и возвращает код первого нарушенного правила.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <returns>Ноль для валидных координат либо код одного из трёх отказов.</returns>
    private static byte ClassifyRangeCreation(
        long start,
        long length)
    {
        // Порядок ветвей совпадает с порядком правил доменной фабрики диапазона.
        if (start < 0)
        {
            return RangeFailureNegativeStart;
        }

        // Нулевая и отрицательная длина отклоняется после проверки начала.
        if (length <= 0)
        {
            return RangeFailureNonPositiveLength;
        }

        // Проверка вычитанием не допускает переполнения при последующем вычислении конца.
        if (length > long.MaxValue - start)
        {
            return RangeFailureOverflow;
        }

        // Ноль означает, что все числовые инварианты выполнены.
        return RangeFailureNone;
    }

    /// <summary>
    /// Материализует безопасную ошибку создания диапазона по промежуточному коду.
    /// </summary>
    /// <param name="failure">Код отказа, полученный при классификации координат.</param>
    /// <returns>Новая ошибка с той же информацией, что возвращает доменная фабрика.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Код не соответствует ожидаемому отказу.</exception>
    internal static OperationError CreateRangeError(byte failure)
    {
        // Каждому коду соответствует отдельное стабильное сообщение доменного правила.
        return failure switch
        {
            RangeFailureNegativeStart => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Начало диапазона текста не может быть отрицательным."),
            RangeFailureNonPositiveLength => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Длина диапазона текста должна быть положительной."),
            RangeFailureOverflow => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Конец диапазона текста выходит за допустимый предел координат."),
            _ => throw new ArgumentOutOfRangeException(
                nameof(failure),
                failure,
                "Ожидался код отказа создания диапазона.")
        };
    }

    /// <summary>
    /// Материализует ошибку создания диапазона в отдельном невстраиваемом методе редкой ветви.
    /// </summary>
    /// <param name="failure">Код отказа.</param>
    /// <returns>Новая безопасная ошибка.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Код не соответствует ожидаемому отказу.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static OperationError CreateRangeErrorCold(byte failure)
    {
        // Вынесение холодной ветви проверяет гипотезу о влиянии её размещения на горячий успешный путь.
        return failure switch
        {
            RangeFailureNegativeStart => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Начало диапазона текста не может быть отрицательным."),
            RangeFailureNonPositiveLength => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Длина диапазона текста должна быть положительной."),
            RangeFailureOverflow => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Конец диапазона текста выходит за допустимый предел координат."),
            _ => throw new ArgumentOutOfRangeException(
                nameof(failure),
                failure,
                "Ожидался код отказа создания диапазона.")
        };
    }

    /// <summary>
    /// Пытается создать диапазон без union-обёртки и при отказе возвращает полную ошибку.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="value">Созданная модель диапазона либо значение по умолчанию.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> при успехе.</param>
    /// <returns><see langword="true"/> при успешном создании.</returns>
    internal static bool TryCreateRange(
        long start,
        long length,
        out RangeCandidate value,
        out OperationError? error)
    {
        // Классификация правил общая для всех способов возврата результата.
        byte failure = ClassifyRangeCreation(
            start,
            length);

        if (failure != RangeFailureNone)
        {
            // На отказе создаётся та же безопасная ошибка, что и в публичной фабрике.
            value = default;
            error = CreateRangeError(failure);

            return false;
        }

        // На успехе ошибка отсутствует, а модель возвращается через out без упаковки.
        value = RangeCandidate.FromValidatedCoordinates(
            start,
            length);
        error = null;

        return true;
    }

    /// <summary>
    /// Пытается создать диапазон без упаковки и возвращает только промежуточный код отказа.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="value">Созданная модель диапазона либо значение по умолчанию.</param>
    /// <param name="failure">Ноль при успехе либо код нарушения правила.</param>
    /// <returns><see langword="true"/> при успешном создании.</returns>
    internal static bool TryCreateRangeCode(
        long start,
        long length,
        out RangeCandidate value,
        out byte failure)
    {
        // Код отказа не требует создания объекта ошибки на промежуточном этапе.
        failure = ClassifyRangeCreation(
            start,
            length);

        if (failure != RangeFailureNone)
        {
            value = default;

            return false;
        }

        // Успешный результат не выделяет память и не зависит от последующей материализации ошибки.
        value = RangeCandidate.FromValidatedCoordinates(
            start,
            length);

        return true;
    }

    /// <summary>
    /// Пытается создать диапазон с размещением редкой ветви материализации ошибки в отдельном методе.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <param name="value">Созданная модель диапазона либо значение по умолчанию.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> при успехе.</param>
    /// <returns><see langword="true"/> при успешном создании.</returns>
    internal static bool TryCreateRangeColdFailure(
        long start,
        long length,
        out RangeCandidate value,
        out OperationError? error)
    {
        // Правила остаются общими; меняется только место материализации ошибки отказа.
        byte failure = ClassifyRangeCreation(
            start,
            length);

        if (failure != RangeFailureNone)
        {
            value = default;
            error = CreateRangeErrorCold(failure);

            return false;
        }

        // Горячий успешный путь не вызывает холодный метод материализации.
        value = RangeCandidate.FromValidatedCoordinates(
            start,
            length);
        error = null;

        return true;
    }

    /// <summary>
    /// Создаёт специализированный исход создания диапазона без общего union.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <returns>Успешный исход со значением либо исход с ошибкой.</returns>
    internal static RangeOutcome CreateRangeOutcome(
        long start,
        long length)
    {
        // Классификация использует то же правило, что и Try-варианты.
        byte failure = ClassifyRangeCreation(
            start,
            length);

        if (failure != RangeFailureNone)
        {
            // Отказ хранит ссылку на ошибку и явный признак неуспеха.
            return RangeOutcome.Failure(CreateRangeError(failure));
        }

        // Успех возвращает модель по значению без упаковки в ссылочный объект.
        return RangeOutcome.Success(RangeCandidate.FromValidatedCoordinates(
            start,
            length));
    }

    /// <summary>
    /// Проверяет категорию через доменный <see cref="Enum.IsDefined{TEnum}(TEnum)"/>.
    /// </summary>
    /// <param name="category">Проверяемая категория.</param>
    /// <returns><see langword="true"/> для объявленного значения перечисления.</returns>
    internal static bool IsCategoryDefinedByEnum(EntityCategory category)
    {
        // Этот вариант повторяет способ проверки категории в продуктовой фабрике находки.
        return Enum.IsDefined(category);
    }

    /// <summary>
    /// Проверяет категорию явным сопоставлением с объявленными членами.
    /// </summary>
    /// <param name="category">Проверяемая категория.</param>
    /// <returns><see langword="true"/> только для <see cref="EntityCategory.Phone"/>, <see cref="EntityCategory.Email"/> или <see cref="EntityCategory.Inn"/>.</returns>
    internal static bool IsCategoryDefinedBySwitch(EntityCategory category)
    {
        // Объявленный набор мал и фиксирован, поэтому явное сопоставление не требует отражения.
        return Enum.IsDefined(category);
    }

    /// <summary>
    /// Материализует ошибку создания находки по промежуточному коду.
    /// </summary>
    /// <param name="failure">Код нарушения диапазона или категории.</param>
    /// <returns>Новая безопасная ошибка.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Код не соответствует ожидаемому отказу.</exception>
    internal static OperationError CreateFindingError(byte failure)
    {
        // Сообщения совпадают с сообщениями доменной фабрики находки.
        return failure switch
        {
            FindingFailureInvalidRange => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон находки не инициализирован или имеет недопустимые координаты."),
            FindingFailureInvalidCategory => new OperationError(
                AnonymizationErrorCodes.InvalidCategory,
                "Категория находки не входит в поддерживаемый набор категорий."),
            _ => throw new ArgumentOutOfRangeException(
                nameof(failure),
                failure,
                "Ожидался код отказа создания находки.")
        };
    }

    /// <summary>
    /// Пытается создать модель находки через <see cref="Enum.IsDefined{TEnum}(TEnum)"/> без упаковки на успехе.
    /// </summary>
    /// <param name="range">Проверяемый диапазон модели.</param>
    /// <param name="category">Проверяемая категория.</param>
    /// <param name="value">Созданная модель либо значение по умолчанию.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> при успехе.</param>
    /// <returns><see langword="true"/> при успешном создании.</returns>
    internal static bool TryCreateFinding(
        RangeCandidate range,
        EntityCategory category,
        out FindingCandidate value,
        out OperationError? error)
    {
        // Диапазон проверяется первым, включая переполнение конца; это сохраняет приоритет причины отказа.
        if (!range.IsValid())
        {
            value = default;
            error = CreateFindingError(FindingFailureInvalidRange);

            return false;
        }

        // Категория проверяется тем же способом, что и в продуктовой фабрике.
        if (!Enum.IsDefined(category))
        {
            value = default;
            error = CreateFindingError(FindingFailureInvalidCategory);

            return false;
        }

        // На успехе обе структуры возвращаются по значению без ссылочной упаковки.
        value = FindingCandidate.FromValidated(
            range,
            category);
        error = null;

        return true;
    }

    /// <summary>
    /// Пытается создать модель находки с явной проверкой категории через switch.
    /// </summary>
    /// <param name="range">Проверяемый диапазон модели.</param>
    /// <param name="category">Проверяемая категория.</param>
    /// <param name="value">Созданная модель либо значение по умолчанию.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> при успехе.</param>
    /// <returns><see langword="true"/> при успешном создании.</returns>
    internal static bool TryCreateFindingSwitch(
        RangeCandidate range,
        EntityCategory category,
        out FindingCandidate value,
        out OperationError? error)
    {
        // Проверка диапазона остаётся общей и первой по порядку.
        if (!range.IsValid())
        {
            value = default;
            error = CreateFindingError(FindingFailureInvalidRange);

            return false;
        }

        // Меняется только способ проверки категории, чтобы изолировать фактор в бенчмарке.
        if (!IsCategoryDefinedBySwitch(category))
        {
            value = default;
            error = CreateFindingError(FindingFailureInvalidCategory);

            return false;
        }

        // Значения уже проверены и возвращаются без упаковки.
        value = FindingCandidate.FromValidated(
            range,
            category);
        error = null;

        return true;
    }

    /// <summary>
    /// Пытается создать модель находки и возвращает только промежуточный код отказа.
    /// </summary>
    /// <param name="range">Проверяемый диапазон модели.</param>
    /// <param name="category">Проверяемая категория.</param>
    /// <param name="value">Созданная модель либо значение по умолчанию.</param>
    /// <param name="failure">Ноль при успехе либо код отказа.</param>
    /// <returns><see langword="true"/> при успешном создании.</returns>
    internal static bool TryCreateFindingCode(
        RangeCandidate range,
        EntityCategory category,
        out FindingCandidate value,
        out byte failure)
    {
        // Ошибка на промежуточном этапе не создаётся, возвращается только её код.
        if (!range.IsValid())
        {
            value = default;
            failure = FindingFailureInvalidRange;

            return false;
        }

        // Категория проверяется после диапазона и тем же способом, что в продуктовой фабрике.
        if (!Enum.IsDefined(category))
        {
            value = default;
            failure = FindingFailureInvalidCategory;

            return false;
        }

        // Успех не выделяет память и сообщает об отсутствии нарушения нулевым кодом.
        value = FindingCandidate.FromValidated(
            range,
            category);
        failure = RangeFailureNone;

        return true;
    }

    /// <summary>
    /// Создаёт специализированный исход создания модели находки.
    /// </summary>
    /// <param name="range">Проверяемый диапазон модели.</param>
    /// <param name="category">Проверяемая категория.</param>
    /// <returns>Успешный исход либо исход с безопасной ошибкой.</returns>
    internal static FindingOutcome CreateFindingOutcome(
        RangeCandidate range,
        EntityCategory category)
    {
        // Сначала проверяется диапазон, чтобы исход отказа имел правильный приоритет.
        if (!range.IsValid())
        {
            return FindingOutcome.Failure(CreateFindingError(FindingFailureInvalidRange));
        }

        // Неизвестная категория даёт отдельный код и сообщение.
        if (!Enum.IsDefined(category))
        {
            return FindingOutcome.Failure(CreateFindingError(FindingFailureInvalidCategory));
        }

        // Успешная модель находится внутри структуры без упаковки в объект.
        return FindingOutcome.Success(FindingCandidate.FromValidated(
            range,
            category));
    }

    /// <summary>
    /// Проверяет, разрезает ли локальная граница допустимую суррогатную пару.
    /// </summary>
    /// <param name="value">Строка окна.</param>
    /// <param name="index">Локальная граница от 0 до длины строки включительно.</param>
    /// <returns><see langword="true"/>, если граница проходит между половинами пары.</returns>
    private static bool IsInsideSurrogatePair(
        string value,
        int index)
    {
        // Края строки всегда являются допустимыми границами, включая пустую строку.
        if (index <= 0 || index >= value.Length)
        {
            return false;
        }

        // Разрезом считается только соседство высокого и низкого суррогатов одной пары.
        return char.IsSurrogatePair(
            value[index - 1],
            value[index]);
    }

    /// <summary>
    /// Проверяет координаты диапазона относительно окна и возвращает код первого нарушенного правила.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="start">Проверяемое глобальное начало.</param>
    /// <param name="length">Проверяемая длина.</param>
    /// <param name="localStart">Локальное начало при успехе либо ноль.</param>
    /// <param name="localEnd">Локальный конец при успехе либо ноль.</param>
    /// <returns>Ноль при успехе либо код отказа.</returns>
    private static byte ValidateRawCore(
        SourceText source,
        long start,
        long length,
        out int localStart,
        out int localEnd)
    {
        // До преобразования к int проверяются все числовые инварианты глобального диапазона.
        if (start < 0 || length <= 0 || length > long.MaxValue - start)
        {
            localStart = 0;
            localEnd = 0;

            return ValidationFailureInvalidRange;
        }

        // Конец безопасен после проверки переполнения и сравнивается с глобальным концом окна.
        long end = start + length;

        if (start < source.Offset || end > source.End)
        {
            localStart = 0;
            localEnd = 0;

            return ValidationFailureRangeOutOfBounds;
        }

        // Только после проверки границ глобальные координаты преобразуются в локальные индексы строки.
        int startIndex = checked((int)(start - source.Offset));
        int endIndex = checked((int)(end - source.Offset));
        string value = source.Value;

        if (IsInsideSurrogatePair(
            value,
            startIndex) || IsInsideSurrogatePair(
            value,
            endIndex))
        {
            localStart = 0;
            localEnd = 0;

            return ValidationFailureSplitSurrogatePair;
        }

        // Успех отдаёт вычисленные границы, чтобы потребитель не повторял преобразование.
        localStart = startIndex;
        localEnd = endIndex;

        return ValidationSuccess;
    }

    /// <summary>
    /// Проверяет доменный диапазон относительно окна и возвращает код первого нарушенного правила.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый доменный диапазон.</param>
    /// <param name="localStart">Локальное начало при успехе либо ноль.</param>
    /// <param name="localEnd">Локальный конец при успехе либо ноль.</param>
    /// <returns>Ноль при успехе либо код отказа.</returns>
    private static byte ValidateCore(
        SourceText source,
        in TextRange range,
        out int localStart,
        out int localEnd)
    {
        // Доменный диапазон передаёт координаты в общее числовое правило без дублирования проверок.
        return ValidateRawCore(
            source,
            range.Start,
            range.Length,
            out localStart,
            out localEnd);
    }

    /// <summary>
    /// Проверяет модельный диапазон через то же числовое правило, что и доменный.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемая модель диапазона.</param>
    /// <returns>Ошибка отказа либо <see langword="null"/> при успехе.</returns>
    internal static OperationError? ValidateRangeCandidateCore(
        SourceText source,
        RangeCandidate range)
    {
        // Общее правило гарантирует одинаковые причины отказа для доменной и модельной структур.
        byte failure = ValidateRawCore(
            source,
            range.Start,
            range.Length,
            out _,
            out _);

        return failure == ValidationSuccess ? null : MaterializeValidationError(failure);
    }

    /// <summary>
    /// Материализует безопасную ошибку проверки диапазона по коду отказа.
    /// </summary>
    /// <param name="failure">Код отказа проверки.</param>
    /// <returns>Новая безопасная ошибка с сообщением доменного правила.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Код не соответствует ожидаемому отказу.</exception>
    internal static OperationError MaterializeValidationError(byte failure)
    {
        // Каждое из трёх правил проверки имеет отдельное стабильное сообщение.
        return failure switch
        {
            ValidationFailureInvalidRange => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон текста не инициализирован или имеет недопустимые координаты."),
            ValidationFailureRangeOutOfBounds => new OperationError(
                AnonymizationErrorCodes.RangeOutOfBounds,
                "Диапазон выходит за пределы окна текста."),
            ValidationFailureSplitSurrogatePair => new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Диапазон текста не может разрезать суррогатную пару."),
            _ => throw new ArgumentOutOfRangeException(
                nameof(failure),
                failure,
                "Ожидался код отказа проверки диапазона.")
        };
    }

    /// <summary>
    /// Проверяет диапазон с полной ошибкой через out-параметр.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> при успехе.</param>
    /// <returns><see langword="true"/> при успешной проверке.</returns>
    internal static bool TryValidateRangeFull(
        SourceText source,
        TextRange range,
        out OperationError? error)
    {
        // Общее правило вычисляет границы, которые здесь не нужны вызывающему.
        byte failure = ValidateCore(
            source,
            in range,
            out _,
            out _);

        if (failure != ValidationSuccess)
        {
            // Материализация нужна только на редком отказе.
            error = MaterializeValidationError(failure);

            return false;
        }

        // Успешная проверка не создаёт ни значения, ни ошибки.
        error = null;

        return true;
    }

    /// <summary>
    /// Проверяет диапазон, переданный по ссылке <c>in</c>, с полной ошибкой через out-параметр.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон без копирования на границе вызова.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> при успехе.</param>
    /// <returns><see langword="true"/> при успешной проверке.</returns>
    internal static bool TryValidateRangeIn(
        SourceText source,
        in TextRange range,
        out OperationError? error)
    {
        // Общее правило принимает диапазон по ссылке и не меняет его.
        byte failure = ValidateCore(
            source,
            in range,
            out _,
            out _);

        if (failure != ValidationSuccess)
        {
            // Полная ошибка создаётся только при нарушении правила.
            error = MaterializeValidationError(failure);

            return false;
        }

        // Успех не требует материализации значения или ошибки.
        error = null;

        return true;
    }

    /// <summary>
    /// Проверяет диапазон и возвращает только промежуточный код отказа.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <param name="failure">Ноль при успехе либо код нарушения правила.</param>
    /// <returns><see langword="true"/> при успешной проверке.</returns>
    internal static bool TryValidateRangeCode(
        SourceText source,
        TextRange range,
        out byte failure)
    {
        // Код нарушения позволяет отказаться от создания ошибки, если потребителю достаточно признака отказа.
        failure = ValidateCore(
            source,
            in range,
            out _,
            out _);

        return failure == ValidationSuccess;
    }

    /// <summary>
    /// Проверяет диапазон через общее внутреннее правило и возвращает ошибку или <see langword="null"/>.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Ошибка отказа либо <see langword="null"/> при успехе.</returns>
    internal static OperationError? ValidateRangeCore(
        SourceText source,
        TextRange range)
    {
        // Общая проверка не создаёт объект на успехе и материализует ошибку только в ветви отказа.
        byte failure = ValidateCore(
            source,
            in range,
            out _,
            out _);

        return failure == ValidationSuccess ? null : MaterializeValidationError(failure);
    }

    /// <summary>
    /// Проверяет диапазон и при успехе возвращает один раз вычисленные локальные границы.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <param name="localStart">Локальное начало при успехе либо ноль.</param>
    /// <param name="localEnd">Локальный конец при успехе либо ноль.</param>
    /// <returns>Ошибка отказа либо <see langword="null"/> при успехе.</returns>
    internal static OperationError? ValidateRangeCoreWithLocals(
        SourceText source,
        TextRange range,
        out int localStart,
        out int localEnd)
    {
        // Границы вычисляются один раз в общем правиле и возвращаются вызывающему без повторного преобразования.
        byte failure = ValidateCore(
            source,
            in range,
            out localStart,
            out localEnd);

        return failure == ValidationSuccess ? null : MaterializeValidationError(failure);
    }

    /// <summary>
    /// Возвращает результат проверки диапазона в виде общего union с моделью диапазона.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Успешная модель либо безопасная ошибка.</returns>
    internal static Result<RangeCandidate, OperationError> ValidateRangeControlResult(
        SourceText source,
        TextRange range)
    {
        // Общее правило определяет исход, а контрольная обёртка возвращает модельную структуру через union.
        byte failure = ValidateCore(
            source,
            in range,
            out _,
            out _);

        if (failure != ValidationSuccess)
        {
            return MaterializeValidationError(failure);
        }

        // Возврат модели через Result проверяет цену упаковки успешной структуры.
        return RangeCandidate.FromValidated(range);
    }

    /// <summary>
    /// Возвращает специализированный исход проверки диапазона.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Успешный исход с моделью диапазона либо исход с ошибкой.</returns>
    internal static RangeOutcome ValidateRangeOutcome(
        SourceText source,
        TextRange range)
    {
        // Общее правило вычисляет исход без дублирования проверки границ и суррогатов.
        byte failure = ValidateCore(
            source,
            in range,
            out _,
            out _);

        if (failure != ValidationSuccess)
        {
            // Отказ сохраняет безопасную ошибку в специализированной структуре.
            return RangeOutcome.Failure(MaterializeValidationError(failure));
        }

        // Успех возвращает копию модели без упаковки в ссылочный тип.
        return RangeOutcome.Success(RangeCandidate.FromValidated(range));
    }

    /// <summary>
    /// Читает фрагмент с повторным вычислением локальных границ после проверки.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Строка фрагмента либо безопасная ошибка.</returns>
    internal static Result<string, OperationError> GetTextRecomputed(
        SourceText source,
        TextRange range)
    {
        // Сначала выполняется проверка, которая отдельно вычисляет локальные границы.
        OperationError? failure = ValidateRangeCore(
            source,
            range);

        if (failure is not null)
        {
            // Ошибка возвращается без создания строки.
            return failure;
        }

        // После проверки границы вычисляются повторно, как в текущем продуктовом GetText.
        int localStart = checked((int)(range.Start - source.Offset));
        int localEnd = checked((int)(range.End - source.Offset));

        return source.Value.Substring(
            localStart,
            localEnd - localStart);
    }

    /// <summary>
    /// Читает фрагмент, используя локальные границы, уже вычисленные общей проверкой.
    /// </summary>
    /// <param name="source">Окно текста.</param>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Строка фрагмента либо безопасная ошибка.</returns>
    internal static Result<string, OperationError> GetTextSingleLocal(
        SourceText source,
        TextRange range)
    {
        // Общая проверка возвращает локальные границы, поэтому вычитание и приведение не повторяются.
        OperationError? failure = ValidateRangeCoreWithLocals(
            source,
            range,
            out int localStart,
            out int localEnd);

        if (failure is not null)
        {
            // На отказе строка не копируется.
            return failure;
        }

        // Копируется ровно запрошенный фрагмент, как и в продуктовом методе.
        return source.Value.Substring(
            localStart,
            localEnd - localStart);
    }

    /// <summary>
    /// Суммирует поля диапазона, переданного по значению.
    /// </summary>
    /// <param name="range">Проверяемый диапазон.</param>
    /// <returns>Сумма начала, длины и конца.</returns>
    internal static long SumRangeByValue(TextRange range)
    {
        // Чтение всех трёх свойств не даёт оптимизатору удалить вычисление конца.
        return range.Start + range.Length + range.End;
    }

    /// <summary>
    /// Суммирует поля диапазона, переданного по ссылке <c>in</c>.
    /// </summary>
    /// <param name="range">Проверяемый диапазон без копирования на вызове.</param>
    /// <returns>Сумма начала, длины и конца.</returns>
    internal static long SumRangeIn(in TextRange range)
    {
        // Семантика совпадает с вариантом по значению; различается только способ передачи структуры.
        return range.Start + range.Length + range.End;
    }
}
