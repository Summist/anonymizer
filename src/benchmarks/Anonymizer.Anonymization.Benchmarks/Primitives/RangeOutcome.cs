using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Специализированный неизменяемый результат проверки диапазона с явным состоянием исхода.
/// </summary>
/// <remarks>
/// Экспериментальная структура стенда хранит значение и ошибку раздельно и не наследует общий union.<br/>
/// Состояние по умолчанию не считается ни успехом, ни отказом: для него <see cref="TryGetValue(out RangeCandidate, out OperationError?)"/>
/// возвращает <see langword="false"/> и <see langword="null"/> в качестве ошибки.
/// </remarks>
internal readonly struct RangeOutcome
{
    private const byte _defaultState = 0;
    private const byte _successState = 1;
    private const byte _failureState = 2;

    private readonly RangeCandidate _value;
    private readonly OperationError? _error;
    private readonly byte _state;

    /// <summary>
    /// Создаёт исход с явно заданным состоянием, значением и ошибкой.
    /// </summary>
    /// <param name="value">Успешное значение или значение по умолчанию для отказа.</param>
    /// <param name="error">Ошибка для неуспешного исхода или <see langword="null"/> для успеха.</param>
    /// <param name="state">Одно из состояний: успех, отказ или неинициализированное значение.</param>
    private RangeOutcome(
        RangeCandidate value,
        OperationError? error,
        byte state)
    {
        // Поля разделены, чтобы потребитель мог проверить исход без преобразования структуры в общий union.
        _value = value;
        _error = error;
        _state = state;
    }

    /// <summary>
    /// Возвращает признак успешного исхода.
    /// </summary>
    public bool IsSuccess => _state == _successState;

    /// <summary>
    /// Возвращает признак ожидаемого отказа.
    /// </summary>
    public bool IsFailure => _state == _failureState;

    /// <summary>
    /// Возвращает успешное значение диапазона.
    /// </summary>
    /// <exception cref="InvalidOperationException">Исход не является успешным.</exception>
    public RangeCandidate Value
    {
        get
        {
            // Значение доступно только у явно успешного исхода; default и отказ не маскируются пустым диапазоном.
            if (_state != _successState)
            {
                throw new InvalidOperationException("Успешное значение диапазона отсутствует.");
            }

            return _value;
        }
    }

    /// <summary>
    /// Возвращает ошибку отказа или <see langword="null"/> для успеха и неинициализированного значения.
    /// </summary>
    public OperationError? Error => _error;

    /// <summary>
    /// Создаёт успешный исход с проверенным значением диапазона.
    /// </summary>
    /// <param name="value">Проверенное значение модели диапазона.</param>
    /// <returns>Успешный исход.</returns>
    public static RangeOutcome Success(RangeCandidate value)
    {
        // Явный флаг отличает успех от default, даже если координаты успешного значения равны нулю.
        return new RangeOutcome(
            value,
            null,
            _successState);
    }

    /// <summary>
    /// Создаёт исход ожидаемого отказа.
    /// </summary>
    /// <param name="error">Безопасная ошибка доменного правила.</param>
    /// <returns>Неуспешный исход.</returns>
    public static RangeOutcome Failure(OperationError error)
    {
        // Ссылка на ошибку сохраняется без дополнительной упаковки и доступна потребителю после проверки состояния.
        return new RangeOutcome(
            default,
            error,
            _failureState);
    }

    /// <summary>
    /// Пытается получить значение или ошибку с различением default от обоих объявленных исходов.
    /// </summary>
    /// <param name="value">Успешное значение или значение по умолчанию.</param>
    /// <param name="error">Ошибка отказа, либо <see langword="null"/> для успеха и default.</param>
    /// <returns><see langword="true"/> только для явно успешного исхода.</returns>
    public bool TryGetValue(
        out RangeCandidate value,
        out OperationError? error)
    {
        // Для успеха ошибка всегда отсутствует, а значение копируется вызывающему по out-параметру.
        if (_state == _successState)
        {
            value = _value;
            error = null;

            return true;
        }

        // Отказ возвращает ошибку, а default остаётся неинициализированным и не притворяется отказом.
        value = default;
        error = _state == _failureState ? _error : null;

        return false;
    }
}
