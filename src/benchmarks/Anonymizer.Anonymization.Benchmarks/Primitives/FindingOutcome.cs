using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Специализированный неизменяемый результат создания находки с явным состоянием исхода.
/// </summary>
/// <remarks>
/// Экспериментальная структура стенда хранит модель находки и ошибку раздельно вместо общей union-обёртки.<br/>
/// Значение по умолчанию не является ни успехом, ни отказом; его состояние проверяется через
/// <see cref="TryGetValue(out FindingCandidate, out OperationError?)"/>.
/// </remarks>
internal readonly struct FindingOutcome
{
    private const byte _defaultState = 0;
    private const byte _successState = 1;
    private const byte _failureState = 2;

    private readonly FindingCandidate _value;
    private readonly OperationError? _error;
    private readonly byte _state;

    /// <summary>
    /// Создаёт исход создания находки с явно заданным состоянием.
    /// </summary>
    /// <param name="value">Успешная модель находки или значение по умолчанию для отказа.</param>
    /// <param name="error">Безопасная ошибка отказа или <see langword="null"/> для успеха.</param>
    /// <param name="state">Состояние исхода: default, успех или отказ.</param>
    private FindingOutcome(
        FindingCandidate value,
        OperationError? error,
        byte state)
    {
        // Отдельное состояние не позволяет неинициализированной структуре выглядеть успешной находкой.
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
    /// Возвращает успешную модель находки.
    /// </summary>
    /// <exception cref="InvalidOperationException">Исход не является успешным.</exception>
    public FindingCandidate Value
    {
        get
        {
            // Успешная модель доступна только после явной проверки состояния исхода.
            if (_state != _successState)
            {
                throw new InvalidOperationException("Успешное значение находки отсутствует.");
            }

            return _value;
        }
    }

    /// <summary>
    /// Возвращает ошибку отказа либо <see langword="null"/> для успеха и default.
    /// </summary>
    public OperationError? Error => _error;

    /// <summary>
    /// Создаёт успешный исход создания находки.
    /// </summary>
    /// <param name="value">Проверенная модель находки.</param>
    /// <returns>Успешный исход.</returns>
    public static FindingOutcome Success(FindingCandidate value)
    {
        // Явный флаг сохраняет различие между успехом и неинициализированным значением структуры.
        return new FindingOutcome(
            value,
            null,
            _successState);
    }

    /// <summary>
    /// Создаёт исход ожидаемого отказа создания находки.
    /// </summary>
    /// <param name="error">Безопасная ошибка правила диапазона или категории.</param>
    /// <returns>Неуспешный исход.</returns>
    public static FindingOutcome Failure(OperationError error)
    {
        // Ошибка — ссылочный тип, поэтому отказ не создаёт дополнительной упаковки при возврате структуры.
        return new FindingOutcome(
            default,
            error,
            _failureState);
    }

    /// <summary>
    /// Пытается получить успешную модель или ошибку с различением default от обоих исходов.
    /// </summary>
    /// <param name="value">Успешная модель либо значение по умолчанию.</param>
    /// <param name="error">Ошибка отказа либо <see langword="null"/> для успеха и default.</param>
    /// <returns><see langword="true"/> только для явно успешного исхода.</returns>
    public bool TryGetValue(
        out FindingCandidate value,
        out OperationError? error)
    {
        // Для успеха значение копируется по out-параметру, а ошибка отсутствует.
        if (_state == _successState)
        {
            value = _value;
            error = null;

            return true;
        }

        // Отказ отдаёт сохранённую ошибку, а default остаётся неинициализированным.
        value = default;
        error = _state == _failureState ? _error : null;

        return false;
    }
}
