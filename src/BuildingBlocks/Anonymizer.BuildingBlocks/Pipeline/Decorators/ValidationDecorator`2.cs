using Anonymizer.BuildingBlocks.Results;

using FluentValidation;
using FluentValidation.Results;

namespace Anonymizer.BuildingBlocks.Pipeline.Decorators;

/// <summary>
/// Выполняет валидаторы FluentValidation перед следующим этапом конвейера и возвращает отказ в <see cref="PipelineError"/>.
/// </summary>
/// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата обработчика.</typeparam>
/// <remarks>
/// Один декоратор обслуживает команды и запросы: его контракт не зависит от маркеров CQRS.<br/>
/// Все зарегистрированные валидаторы вызываются последовательно с исходным запросом и одним токеном отмены;<br/>
/// ошибки объединяются в порядке вызова и возвращаются как <see cref="PipelineError"/> с вариантом <see cref="ValidationFailed"/>.<br/>
/// При любой ошибке следующий этап не вызывается; после успешной валидации его результат возвращается без изменений.<br/>
/// Ноль валидаторов — ошибка конфигурации: валидируемая операция не должна выполняться без проверок.<br/>
/// Технические исключения и отмена не перехватываются и не превращаются в <see cref="PipelineError"/>.
/// </remarks>
public sealed class ValidationDecorator<TRequest, TResult>
    : IPipeline<TRequest, Result<TResult, PipelineError>>
{
    /// <summary>
    /// Следующий этап конвейера, вызываемый только при успешной валидации запроса.
    /// </summary>
    private readonly IPipeline<TRequest, Result<TResult, PipelineError>> _next;

    /// <summary>
    /// Зафиксированный набор валидаторов, последовательно проверяющих входной запрос.
    /// </summary>
    private readonly IReadOnlyList<IValidator<TRequest>> _validators;

    /// <summary>
    /// Создаёт декоратор валидации с проверенной коллекцией валидаторов.
    /// </summary>
    /// <param name="next">Следующий этап конвейера, обычно адаптер бизнес-обработчика.</param>
    /// <param name="validators">Все валидаторы запроса; должен быть хотя бы один.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="next"/> или <paramref name="validators"/> равен <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// В <paramref name="validators"/> нет ни одного валидатора.
    /// </exception>
    public ValidationDecorator(
        IPipeline<TRequest, Result<TResult, PipelineError>> next,
        IEnumerable<IValidator<TRequest>> validators)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(validators);

        // Материализуем перечисление один раз: набор валидаторов фиксируется на время жизни декоратора.
        IValidator<TRequest>[] validatorList = validators.ToArray();

        if (validatorList.Length == 0)
        {
            // Отсутствие валидатора у валидируемой операции считаем ошибкой сборки графа зависимостей.
            throw new InvalidOperationException(
                $"Для {typeof(TRequest).Name} не зарегистрирован ни один валидатор.");
        }

        // Сохраняем следующий этап и неизменяемую коллекцию валидаторов.
        _next = next;
        _validators = validatorList;
    }

    /// <summary>
    /// Проверяет запрос всеми валидаторами и вызывает следующий этап только при отсутствии ошибок.
    /// </summary>
    /// <param name="request">Команда или запрос для проверки и выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="PipelineError"/> с вариантом <see cref="ValidationFailed"/> при ошибках входных данных<br/>
    /// либо неизменённый результат следующего этапа, включая его успешный вариант или иную ошибку.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/> до или во время валидации.
    /// </exception>
    public async Task<Result<TResult, PipelineError>> ExecuteAsync(
        TRequest request,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до запуска валидаторов и следующего этапа.
        ArgumentNullException.ThrowIfNull(request);

        // Предотменённый вызов не должен начинать даже валидацию.
        cancellationToken.ThrowIfCancellationRequested();

        // Накапливаем ошибки всех валидаторов: ранний выход потерял бы часть диагностики.
        var failures = new List<ValidationFailure>();

        foreach (IValidator<TRequest> validator in _validators)
        {
            // Предыдущий валидатор мог отменить токен, даже вернув успешный результат.
            cancellationToken.ThrowIfCancellationRequested();

            // Передаём тот же запрос и токен; исключения и отмена распространяются наружу.
            ValidationResult validationResult = await validator
                .ValidateAsync(
                    request,
                    cancellationToken)
                .ConfigureAwait(false);

            // Сохраняем ошибки невалидного валидатора в детерминированном порядке.
            if (!validationResult.IsValid)
            {
                failures.AddRange(validationResult.Errors);
            }
        }

        // Отмена во время последней проверки имеет приоритет и при наличии ошибок полей.
        cancellationToken.ThrowIfCancellationRequested();

        // При любой ошибке возвращаем внешний PipelineError с вариантом ValidationFailed и не вызываем бизнес-обработчик.
        if (failures.Count > 0)
        {
            PipelineError error = failures.ToValidationFailed();

            return error;
        }

        // Все проверки успешны: результат следующего этапа возвращается без изменений.
        return await _next
            .ExecuteAsync(
                request,
                cancellationToken)
            .ConfigureAwait(false);
    }
}
