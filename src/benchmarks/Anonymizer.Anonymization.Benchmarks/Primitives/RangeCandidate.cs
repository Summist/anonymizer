using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Контрольная модель диапазона той же формы и правил, что и доменный <see cref="TextRange"/>.
/// </summary>
/// <remarks>
/// Модель нужна только для сопоставления стоимости представления результата и не является продуктовым API.<br/>
/// Значение создаётся через <see cref="Create(long, long)"/> или внутренний конструктор для уже проверенных координат.
/// </remarks>
internal readonly record struct RangeCandidate
{
    /// <summary>
    /// Возвращает начало диапазона в UTF-16-координатах.
    /// </summary>
    public long Start { get; }

    /// <summary>
    /// Возвращает положительную длину диапазона в UTF-16 code units.
    /// </summary>
    public long Length { get; }

    /// <summary>
    /// Возвращает конец диапазона, не входящий в него.
    /// </summary>
    public long End => Start + Length;

    /// <summary>
    /// Создаёт модель диапазона из уже проверенных координат.
    /// </summary>
    /// <param name="start">Проверенное неотрицательное начало.</param>
    /// <param name="length">Проверенная положительная длина.</param>
    private RangeCandidate(
        long start,
        long length)
    {
        // Закрытый конструктор не позволяет получить невалидную модель в обход общей фабрики.
        Start = start;
        Length = length;
    }

    /// <summary>
    /// Создаёт модель диапазона с правилами, совпадающими с <see cref="TextRange.Create(long, long)"/>.
    /// </summary>
    /// <param name="start">Начало диапазона.</param>
    /// <param name="length">Длина диапазона.</param>
    /// <returns>Успешная модель или безопасная ошибка с кодом <c>anonymization.invalid_range</c>.</returns>
    public static Result<RangeCandidate, OperationError> Create(
        long start,
        long length)
    {
        // Отрицательное начало отклоняется первым, как и в доменной фабрике.
        if (start < 0)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Начало диапазона текста не может быть отрицательным.");
        }

        // Нулевая и отрицательная длина не задают непустой полуоткрытый диапазон.
        if (length <= 0)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Длина диапазона текста должна быть положительной.");
        }

        // Переполнение проверяется до сложения, чтобы конец диапазона не стал отрицательным.
        if (length > long.MaxValue - start)
        {
            return new OperationError(
                AnonymizationErrorCodes.InvalidRange,
                "Конец диапазона текста выходит за допустимый предел координат.");
        }

        // Все инварианты выполнены, поэтому создаём модель по значению.
        return new RangeCandidate(
            start,
            length);
    }

    /// <summary>
    /// Создаёт модель из уже проверенного диапазона без повторной валидации.
    /// </summary>
    /// <param name="range">Проверенный доменный диапазон.</param>
    /// <returns>Модель с теми же координатами.</returns>
    internal static RangeCandidate FromValidated(TextRange range)
    {
        // Копируем только публичные координаты уже проверенного значения.
        return new RangeCandidate(
            range.Start,
            range.Length);
    }

    /// <summary>
    /// Создаёт модель из координат, проверенных общим внутренним правилом стенда.
    /// </summary>
    /// <param name="start">Проверенное неотрицательное начало.</param>
    /// <param name="length">Проверенная положительная длина без переполнения конца.</param>
    /// <returns>Модель диапазона.</returns>
    internal static RangeCandidate FromValidatedCoordinates(
        long start,
        long length)
    {
        // Вызывающий уже выполнил проверку инвариантов, поэтому дополнительная ветка не нужна.
        return new RangeCandidate(
            start,
            length);
    }

    /// <summary>
    /// Проверяет, что модель удовлетворяет тем же числовым инвариантам, что и доменный диапазон.
    /// </summary>
    /// <returns><see langword="true"/> для инициализированного непустого диапазона без переполнения.</returns>
    internal bool IsValid()
    {
        // Значение по умолчанию имеет нулевую длину и не проходит первую проверку.
        return Start >= 0 && Length > 0 && Length <= long.MaxValue - Start;
    }
}
