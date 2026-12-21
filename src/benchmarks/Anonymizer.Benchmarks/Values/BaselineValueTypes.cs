using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Exceptions;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Benchmarks.Values;

/// <summary>
/// Экспериментальная копия прежнего классового диапазона для сравнения со структурным <c>TextRange</c>.
/// </summary>
/// <remarks>
/// Нужна только для бенчмарков и GC-проб и повторяет проверки доменного диапазона.<br/>
/// Не является частью публичного API модуля; используется как базовая линия «как было до структур».
/// </remarks>
internal sealed record TextRangeClass
{
    /// <summary>
    /// Возвращает начало диапазона; позиция входит в диапазон.
    /// </summary>
    public long Start { get; }

    /// <summary>
    /// Возвращает длину диапазона; всегда больше нуля для значения, созданного через <see cref="Create"/>.
    /// </summary>
    public long Length { get; }

    /// <summary>
    /// Возвращает конец диапазона, не входящий в него.
    /// </summary>
    public long End => Start + Length;

    /// <summary>
    /// Создаёт объект диапазона с уже проверенными координатами.
    /// </summary>
    /// <param name="start">Проверенное начало диапазона.</param>
    /// <param name="length">Проверенная длина диапазона.</param>
    private TextRangeClass(long start, long length)
    {
        // Конструктор закрыт, чтобы снаружи диапазон создавался только фабрикой с проверками.
        Start = start;
        Length = length;
    }

    /// <summary>
    /// Создаёт непустой полуоткрытый диапазон по началу и длине.
    /// </summary>
    /// <param name="start">Неотрицательное начало диапазона.</param>
    /// <param name="length">Положительная длина диапазона.</param>
    /// <returns>Новый диапазон <c>[start, start + length)</c>.</returns>
    /// <exception cref="AnonymizationDomainException">
    /// Начало отрицательно, длина не положительна или конец выходит за пределы <see cref="long"/>.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidRange"/>.
    /// </exception>
    public static TextRangeClass Create(long start, long length)
    {
        // Повторяем проверки доменного TextRange, чтобы сравнение времени было сопоставимым.
        if (start < 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Начало диапазона текста не может быть отрицательным.");
        }

        // Нулевая и отрицательная длина запрещены так же, как в доменном диапазоне.
        if (length <= 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Длина диапазона текста должна быть положительной.");
        }

        // До сложения проверяем, что вычисляемый конец не переполнит long.
        if (length > long.MaxValue - start)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Конец диапазона текста выходит за допустимый предел координат.");
        }

        // Возвращаем класс, который требует отдельной аллокации в куче.
        return new TextRangeClass(start, length);
    }
}

/// <summary>
/// Экспериментальная копия прежней классовой находки с классовым диапазоном для базовой линии замеров.
/// </summary>
/// <remarks>
/// Нужна только для сравнения со структурными доменными типами и не является частью публичного API модуля.
/// </remarks>
internal sealed record FindingClass
{
    /// <summary>
    /// Возвращает диапазон текста.
    /// </summary>
    public TextRangeClass Range { get; }

    /// <summary>
    /// Возвращает категорию возможных персональных данных.
    /// </summary>
    public EntityCategory Category { get; }

    /// <summary>
    /// Создаёт объект находки с уже проверенными диапазоном и категорией.
    /// </summary>
    /// <param name="range">Проверенный диапазон текста.</param>
    /// <param name="category">Проверенная категория сущности.</param>
    private FindingClass(TextRangeClass range, EntityCategory category)
    {
        // Конструктор закрыт: снаружи находка создаётся только фабричным методом.
        Range = range;
        Category = category;
    }

    /// <summary>
    /// Создаёт объект находки для диапазона и поддерживаемой категории.
    /// </summary>
    /// <param name="range">Проверенный диапазон текста; не может быть <see langword="null"/>.</param>
    /// <param name="category">Категория из фиксированного набора <see cref="EntityCategory"/>.</param>
    /// <returns>Новая неизменяемая находка-класс.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="range"/> равен <see langword="null"/>.</exception>
    /// <exception cref="AnonymizationDomainException">
    /// Значение <paramref name="category"/> не определено в <see cref="EntityCategory"/>.<br/>
    /// Код ошибки — <see cref="AnonymizationDomainErrorCode.InvalidCategory"/>.
    /// </exception>
    public static FindingClass Create(TextRangeClass range, EntityCategory category)
    {
        // Повторяем проверку null, чтобы поведение фабрики совпадало с прежней доменной находкой.
        ArgumentNullException.ThrowIfNull(range);

        // Повторяем проверку категории, чтобы стоимость фабрики была сопоставимой с прежней доменной находкой.
        if (!Enum.IsDefined(category))
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidCategory,
                "Категория сущности не входит в поддерживаемый набор категорий.");
        }

        // Возвращаем класс: вместе с TextRangeClass это два объекта в куче на одну находку.
        return new FindingClass(range, category);
    }
}

/// <summary>
/// Экспериментальная гибридная находка-класс с доменным структурным диапазоном внутри.
/// </summary>
/// <remarks>
/// Нужна только для бенчмарков: показывает эффект перехода на структуру у одного <c>TextRange</c>.<br/>
/// Семантика совпадает с доменной <c>Finding</c>, но сама находка остаётся классом.
/// </remarks>
internal sealed record FindingClassWithStructRange
{
    /// <summary>
    /// Возвращает диапазон текста.
    /// </summary>
    public TextRange Range { get; }

    /// <summary>
    /// Возвращает категорию возможных персональных данных.
    /// </summary>
    public EntityCategory Category { get; }

    /// <summary>
    /// Создаёт гибридную находку с уже проверенными диапазоном и категорией.
    /// </summary>
    /// <param name="range">Проверенный доменный диапазон-структура.</param>
    /// <param name="category">Проверенная категория сущности.</param>
    private FindingClassWithStructRange(TextRange range, EntityCategory category)
    {
        // Конструктор закрыт: снаружи находка создаётся только фабричным методом.
        Range = range;
        Category = category;
    }

    /// <summary>
    /// Создаёт гибридную находку для диапазона и поддерживаемой категории.
    /// </summary>
    /// <param name="range">Непустой доменный диапазон-структура; значение по умолчанию недопустимо.</param>
    /// <param name="category">Категория из фиксированного набора <see cref="EntityCategory"/>.</param>
    /// <returns>Новая неизменяемая гибридная находка.</returns>
    /// <exception cref="AnonymizationDomainException">
    /// Диапазон пуст (код <see cref="AnonymizationDomainErrorCode.InvalidRange"/>) или категория не определена<br/>
    /// (код <see cref="AnonymizationDomainErrorCode.InvalidCategory"/>).
    /// </exception>
    public static FindingClassWithStructRange Create(TextRange range, EntityCategory category)
    {
        // Проверяем диапазон до категории, чтобы гибридная фабрика отклоняла default так же, как доменная.
        if (range.Start < 0 || range.Length <= 0)
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidRange,
                "Диапазон находки не инициализирован или имеет недопустимые координаты.");
        }

        // Повторяем проверку категории, чтобы стоимость фабрики была сопоставимой с доменной находкой.
        if (!Enum.IsDefined(category))
        {
            throw new AnonymizationDomainException(
                AnonymizationDomainErrorCode.InvalidCategory,
                "Категория сущности не входит в поддерживаемый набор категорий.");
        }

        // Возвращаем класс: структурный диапазон лежит внутри него и не создаёт второй объект в куче.
        return new FindingClassWithStructRange(range, category);
    }
}
