using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.BuildingBlocks.Pipeline.Decorators;

/// <summary>
/// Проверяет требования авторизации до валидации и бизнес-обработчика и возвращает отказы в <see cref="PipelineError"/>.
/// </summary>
/// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата обработчика.</typeparam>
/// <remarks>
/// Декоратор находится снаружи валидации и адаптера: при отказе авторизации валидаторы и обработчик не вызываются.<br/>
/// Анонимная политика не зависит от <see cref="IPermissionChecker"/> и может создаваться с <see langword="null"/> checker-ом.<br/>
/// Защищённая политика требует подтверждённой личности и наличия всех разрешений; отсутствие checker-а — ошибка конфигурации,<br/>
/// обнаруживаемая конструктором. Отсутствие личности даёт <see cref="Unauthenticated"/>, отсутствие разрешения — <see cref="Forbidden"/>.<br/>
/// Технические исключения checker-а и следующего этапа не перехватываются; отмена имеет приоритет над исходом проверки.
/// </remarks>
public sealed class AuthorizationDecorator<TRequest, TResult>
    : IPipeline<TRequest, Result<TResult, PipelineError>>
{
    /// <summary>
    /// Следующий этап конвейера, вызываемый только при успешной проверке доступа.
    /// </summary>
    private readonly IPipeline<TRequest, Result<TResult, PipelineError>> _next;

    /// <summary>
    /// Сервис проверки личности и системных разрешений; для анонимной политики не требуется.
    /// </summary>
    private readonly IPermissionChecker? _permissionChecker;

    /// <summary>
    /// Неизменяемые требования к авторизации текущего типа запроса.
    /// </summary>
    private readonly AuthorizationPolicy _policy;

    /// <summary>
    /// Создаёт декоратор авторизации с проверенными зависимостями и зафиксированной политикой.
    /// </summary>
    /// <param name="next">Следующий этап конвейера: валидация с адаптером либо адаптер бизнес-обработчика.</param>
    /// <param name="permissionChecker">Проверяющий личность и разрешения; для анонимной политики может быть <see langword="null"/>.</param>
    /// <param name="policy">Политика, построенная по атрибутам типа <typeparamref name="TRequest"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="next"/> или <paramref name="policy"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Политика требует аутентификацию или разрешения, но <paramref name="permissionChecker"/> равен <see langword="null"/>.
    /// </exception>
    public AuthorizationDecorator(
        IPipeline<TRequest, Result<TResult, PipelineError>> next,
        IPermissionChecker? permissionChecker,
        AuthorizationPolicy policy)
    {
        // Проверяем обязательные зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(policy);

        // Защищённая операция не может выполняться без checker-а: отказ должен быть ошибкой сборки конвейера, а не пропуском проверки.
        if (!policy.IsAnonymous && permissionChecker is null)
        {
            throw new InvalidOperationException(
                $"Для защищённой политики авторизации типа '{typeof(TRequest).Name}' не передан {nameof(IPermissionChecker)}. " +
                "Зарегистрируйте реализацию IPermissionChecker или отметьте операцию атрибутом [AllowAnonymous].");
        }

        // Сохраняем следующий этап, checker (для анонимной политики допустим null) и неизменяемую политику.
        _next = next;
        _permissionChecker = permissionChecker;
        _policy = policy;
    }

    /// <summary>
    /// Проверяет авторизацию запроса и при успехе вызывает следующий этап ровно один раз с исходными аргументами.
    /// </summary>
    /// <param name="request">Команда или запрос для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// Успешный результат следующего этапа без изменений либо <see cref="PipelineError"/> с вариантом<br/>
    /// <see cref="Unauthenticated"/> или <see cref="Forbidden"/>. Ошибки валидации и бизнес-отказы остаются<br/>
    /// частью результата следующего этапа.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Фактический тип запроса отличается от типа, для которого зарегистрирована политика.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/> до проверок, внутри checker-а или перед следующим этапом.
    /// </exception>
    public async Task<Result<TResult, PipelineError>> ExecuteAsync(
        TRequest request,
        CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова и предотмену до любых обращений к checker-у и следующему этапу.
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        // Контравариантность интерфейса не должна переносить политику базового типа на другую операцию.
        if (request.GetType() != typeof(TRequest))
        {
            throw new InvalidOperationException(
                $"Для запроса типа '{request.GetType().Name}' требуется собственный конвейер вместо '{typeof(TRequest).Name}'.");
        }

        // Анонимная политика не зависит от checker-а: он может отсутствовать и не вызывается.
        if (!_policy.IsAnonymous)
        {
            // Читаем поле в локальную переменную, чтобы состояние null-check было единым на время проверок.
            IPermissionChecker? permissionChecker = _permissionChecker;

            // Защищённая политика без подтверждённой личности не проверяет разрешения и не пускает дальше.
            if (permissionChecker is null || !permissionChecker.IsAuthenticated)
            {
                // Отмена внутри checker-а имеет приоритет и не превращается в отказ Unauthenticated.
                cancellationToken.ThrowIfCancellationRequested();

                PipelineError unauthenticated = new Unauthenticated();

                return unauthenticated;
            }

            // После успешной проверки личности отмена тоже должна остановить выполнение до проверки разрешений.
            cancellationToken.ThrowIfCancellationRequested();

            // Проверяем все разрешения в порядке политики; первое отсутствующее запрещает выполнение.
            foreach (string permission in _policy.RequiredPermissions)
            {
                if (!permissionChecker.HasPermission(permission))
                {
                    // Отмена внутри HasPermission не превращается в отказ Forbidden.
                    cancellationToken.ThrowIfCancellationRequested();

                    PipelineError forbidden = new Forbidden();

                    return forbidden;
                }

                // Даже успешная проверка разрешения не должна продолжать работу после отмены токена.
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        // Финальная проверка отмены гарантирует, что анонимный или разрешённый вызов не начнёт следующий этап после отмены.
        cancellationToken.ThrowIfCancellationRequested();

        // Только после успешных проверок вызываем следующий этап ровно один раз с теми же запросом и токеном.
        return await _next
            .ExecuteAsync(
                request,
                cancellationToken)
            .ConfigureAwait(false);
    }
}
