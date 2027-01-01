using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Anonymizer.BuildingBlocks.DependencyInjection;

/// <summary>
/// Централизованно регистрирует команды, запросы, валидаторы, авторизацию и необязательные внешние декораторы в <see cref="IServiceCollection"/>.
/// </summary>
/// <remarks>
/// Каждый сценарий публикует единственный внешний контракт <c>IPipeline&lt;TRequest, Result&lt;TResult, PipelineError&gt;&gt;</c>.<br/>
/// Внутренний бизнес-обработчик регистрируется keyed под приватным ключом и доступен только фабрике конвейера.<br/>
/// Цепочка вызова: keyed-обработчик → адаптер → при валидации ValidationDecorator → AuthorizationDecorator → внешние декораторы.<br/>
/// Политика авторизации строится по метаданным типа один раз при регистрации; IPermissionChecker резолвится только<br/>
/// для неанонимной политики. Все методы ищут существующие регистрации явно и не применяют сканирование сборок или рефлексию.
/// </remarks>
public static class PipelineServiceCollectionExtensions
{
    /// <summary>
    /// Регистрирует команду с адаптером и декоратором авторизации в едином контракте <c>IPipeline&lt;TCommand, Result&lt;TResult, PipelineError&gt;&gt;</c>.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата команды.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика команды.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх авторизации; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Метаданные авторизации команды отсутствуют или невалидны, либо для команды или типа обработчика уже зарегистрирован несовместимый конвейер или публичный контракт обработчика.
    /// </exception>
    /// <remarks>
    /// Политика строится через <see cref="AuthorizationPolicyResolver"/> до изменения коллекции, поэтому ошибка метаданных<br/>
    /// обнаруживается при регистрации. Анонимная политика не требует регистрации <see cref="IPermissionChecker"/>; для защищённой<br/>
    /// отсутствие зарегистрированного checker-а даёт <see cref="InvalidOperationException"/> при разрешении конвейера.
    /// </remarks>
    public static IServiceCollection AddCommandPipeline<TCommand, TResult, THandler>(
        this IServiceCollection services,
        Func<IServiceProvider,
            IPipeline<TCommand, Result<TResult, PipelineError>>,
            IPipeline<TCommand, Result<TResult, PipelineError>>>? decorate = null)
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        // Проверяем коллекцию до построения политики, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Строим политику один раз при регистрации: невалидные или отсутствующие метаданные не меняют коллекцию.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<TCommand>();

        // Регистрируем keyed-обработчик только после успешной проверки всех конфликтов.
        object handlerKey = RegisterHandler<TCommand, TResult, THandler>(
            services,
            typeof(ICommandHandler<TCommand, TResult>));

        // Публикуем единственный внешний контракт: keyed handler → адаптер → авторизация → внешние декораторы.
        services.AddScoped(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);

            IPipeline<TCommand, Result<TResult, PipelineError>> adapter =
                new CommandHandlerAdapter<TCommand, TResult>(handler);

            // Авторизация оборачивает адаптер и получает checker только для неанонимной политики.
            IPipeline<TCommand, Result<TResult, PipelineError>> authorization =
                Authorize(
                    provider,
                    adapter,
                    policy);

            // Внешний decorate применяется последним и потому выполняется первым.
            if (decorate is null)
            {
                return authorization;
            }

            return decorate(
                provider,
                authorization);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Регистрирует запрос с адаптером и декоратором авторизации в едином контракте <c>IPipeline&lt;TQuery, Result&lt;TResult, PipelineError&gt;&gt;</c>.
    /// </summary>
    /// <typeparam name="TQuery">Тип запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика запроса.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх авторизации; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Метаданные авторизации запроса отсутствуют или невалидны, либо для запроса или типа обработчика уже зарегистрирован несовместимый конвейер или публичный контракт обработчика.
    /// </exception>
    /// <remarks>
    /// Политика строится через <see cref="AuthorizationPolicyResolver"/> до изменения коллекции, поэтому ошибка метаданных<br/>
    /// обнаруживается при регистрации. Анонимная политика не требует регистрации <see cref="IPermissionChecker"/>; для защищённой<br/>
    /// отсутствие зарегистрированного checker-а даёт <see cref="InvalidOperationException"/> при разрешении конвейера.
    /// </remarks>
    public static IServiceCollection AddQueryPipeline<TQuery, TResult, THandler>(
        this IServiceCollection services,
        Func<IServiceProvider,
            IPipeline<TQuery, Result<TResult, PipelineError>>,
            IPipeline<TQuery, Result<TResult, PipelineError>>>? decorate = null)
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
    {
        // Проверяем коллекцию до построения политики, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Строим политику один раз при регистрации: невалидные или отсутствующие метаданные не меняют коллекцию.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<TQuery>();

        // Регистрируем keyed-обработчик только после успешной проверки всех конфликтов.
        object handlerKey = RegisterHandler<TQuery, TResult, THandler>(
            services,
            typeof(IQueryHandler<TQuery, TResult>));

        // Публикуем единственный внешний контракт: keyed handler → адаптер → авторизация → внешние декораторы.
        services.AddScoped(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);

            IPipeline<TQuery, Result<TResult, PipelineError>> adapter =
                new QueryHandlerAdapter<TQuery, TResult>(handler);

            // Авторизация оборачивает адаптер и получает checker только для неанонимной политики.
            IPipeline<TQuery, Result<TResult, PipelineError>> authorization =
                Authorize(
                    provider,
                    adapter,
                    policy);

            // Внешний decorate применяется последним и потому выполняется первым.
            if (decorate is null)
            {
                return authorization;
            }

            return decorate(
                provider,
                authorization);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Регистрирует валидируемую команду с валидатором, авторизацией и единым контрактом <c>IPipeline&lt;TCommand, Result&lt;TResult, PipelineError&gt;&gt;</c>.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата команды.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика команды.</typeparam>
    /// <typeparam name="TValidator">Тип основного валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх авторизации; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Метаданные авторизации команды отсутствуют или невалидны, либо для команды или типа обработчика уже зарегистрирован несовместимый конвейер или публичный контракт обработчика.
    /// </exception>
    /// <remarks>
    /// Цепочка вызова: keyed-обработчик → адаптер → ValidationDecorator → AuthorizationDecorator → внешние декораторы,<br/>
    /// поэтому авторизация выполняется до валидации, а валидация — до бизнес-обработчика. Основной и дополнительные<br/>
    /// валидаторы регистрируются scoped без дубликатов через <see cref="AddCommandValidator{TCommand, TValidator}"/>.<br/>
    /// Анонимная политика не требует регистрации <see cref="IPermissionChecker"/>; для защищённой отсутствие checker-а<br/>
    /// даёт <see cref="InvalidOperationException"/> при разрешении конвейера.
    /// </remarks>
    public static IServiceCollection AddValidatedCommandPipeline<TCommand, TResult, THandler, TValidator>(
        this IServiceCollection services,
        Func<IServiceProvider,
            IPipeline<TCommand, Result<TResult, PipelineError>>,
            IPipeline<TCommand, Result<TResult, PipelineError>>>? decorate = null)
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
        where TValidator : class, IValidator<TCommand>
    {
        // Проверяем коллекцию до построения политики, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Строим политику один раз при регистрации до регистрации handler-а и валидатора.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<TCommand>();

        // Регистрируем внутренний обработчик только после успешной проверки всех конфликтов.
        object handlerKey = RegisterHandler<TCommand, TResult, THandler>(
            services,
            typeof(ICommandHandler<TCommand, TResult>));

        // Сохраняем порядок валидаторов без повторной регистрации одного типа.
        AddCommandValidator<TCommand, TValidator>(services);

        // Публикуем единственный внешний контракт: keyed handler → адаптер → валидация → авторизация → внешние декораторы.
        services.AddScoped(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);

            IPipeline<TCommand, Result<TResult, PipelineError>> adapter =
                new CommandHandlerAdapter<TCommand, TResult>(handler);

            IPipeline<TCommand, Result<TResult, PipelineError>> validation =
                new ValidationDecorator<TCommand, TResult>(
                    adapter,
                    provider.GetServices<IValidator<TCommand>>());

            // Авторизация находится снаружи валидации и получает checker только для неанонимной политики.
            IPipeline<TCommand, Result<TResult, PipelineError>> authorization =
                Authorize(
                    provider,
                    validation,
                    policy);

            // Внешний decorate применяется последним и потому выполняется первым.
            if (decorate is null)
            {
                return authorization;
            }

            return decorate(
                provider,
                authorization);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Регистрирует валидируемый запрос с валидатором, авторизацией и единым контрактом <c>IPipeline&lt;TQuery, Result&lt;TResult, PipelineError&gt;&gt;</c>.
    /// </summary>
    /// <typeparam name="TQuery">Тип запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика запроса.</typeparam>
    /// <typeparam name="TValidator">Тип основного валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх авторизации; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Метаданные авторизации запроса отсутствуют или невалидны, либо для запроса или типа обработчика уже зарегистрирован несовместимый конвейер или публичный контракт обработчика.
    /// </exception>
    /// <remarks>
    /// Цепочка вызова: keyed-обработчик → адаптер → ValidationDecorator → AuthorizationDecorator → внешние декораторы,<br/>
    /// поэтому авторизация выполняется до валидации, а валидация — до бизнес-обработчика. Основной и дополнительные<br/>
    /// валидаторы регистрируются scoped без дубликатов через <see cref="AddQueryValidator{TQuery, TValidator}"/>.<br/>
    /// Анонимная политика не требует регистрации <see cref="IPermissionChecker"/>; для защищённой отсутствие checker-а<br/>
    /// даёт <see cref="InvalidOperationException"/> при разрешении конвейера.
    /// </remarks>
    public static IServiceCollection AddValidatedQueryPipeline<TQuery, TResult, THandler, TValidator>(
        this IServiceCollection services,
        Func<IServiceProvider,
            IPipeline<TQuery, Result<TResult, PipelineError>>,
            IPipeline<TQuery, Result<TResult, PipelineError>>>? decorate = null)
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
        where TValidator : class, IValidator<TQuery>
    {
        // Проверяем коллекцию до построения политики, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Строим политику один раз при регистрации до регистрации handler-а и валидатора.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<TQuery>();

        // Регистрируем внутренний обработчик только после успешной проверки всех конфликтов.
        object handlerKey = RegisterHandler<TQuery, TResult, THandler>(
            services,
            typeof(IQueryHandler<TQuery, TResult>));

        // Сохраняем порядок валидаторов без повторной регистрации одного типа.
        AddQueryValidator<TQuery, TValidator>(services);

        // Публикуем единственный внешний контракт: keyed handler → адаптер → валидация → авторизация → внешние декораторы.
        services.AddScoped(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);

            IPipeline<TQuery, Result<TResult, PipelineError>> adapter =
                new QueryHandlerAdapter<TQuery, TResult>(handler);

            IPipeline<TQuery, Result<TResult, PipelineError>> validation =
                new ValidationDecorator<TQuery, TResult>(
                    adapter,
                    provider.GetServices<IValidator<TQuery>>());

            // Авторизация находится снаружи валидации и получает checker только для неанонимной политики.
            IPipeline<TQuery, Result<TResult, PipelineError>> authorization =
                Authorize(
                    provider,
                    validation,
                    policy);

            // Внешний decorate применяется последним и потому выполняется первым.
            if (decorate is null)
            {
                return authorization;
            }

            return decorate(
                provider,
                authorization);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Добавляет дополнительный scoped-валидатор для команды.
    /// </summary>
    /// <typeparam name="TCommand">Тип проверяемой команды.</typeparam>
    /// <typeparam name="TValidator">Тип валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <remarks>
    /// Разные типы валидаторов накапливаются в порядке регистрации и выполняются все;<br/>
    /// повторная регистрация того же типа не добавляет дубликат.
    /// </remarks>
    public static IServiceCollection AddCommandValidator<TCommand, TValidator>(this IServiceCollection services)
        where TValidator : class, IValidator<TCommand>
    {
        // Проверяем коллекцию до изменения, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Делегируем общую регистрацию scoped-валидатора без дубликатов одного типа реализации.
        return AddValidator<TCommand, TValidator>(services);
    }

    /// <summary>
    /// Добавляет дополнительный scoped-валидатор для запроса.
    /// </summary>
    /// <typeparam name="TQuery">Тип проверяемого запроса.</typeparam>
    /// <typeparam name="TValidator">Тип валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <remarks>
    /// Разные типы валидаторов накапливаются в порядке регистрации и выполняются все;<br/>
    /// повторная регистрация того же типа не добавляет дубликат.
    /// </remarks>
    public static IServiceCollection AddQueryValidator<TQuery, TValidator>(this IServiceCollection services)
        where TValidator : class, IValidator<TQuery>
    {
        // Проверяем коллекцию до изменения, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Делегируем общую регистрацию scoped-валидатора без дубликатов одного типа реализации.
        return AddValidator<TQuery, TValidator>(services);
    }

    /// <summary>
    /// Создаёт декоратор авторизации и резолвит <see cref="IPermissionChecker"/> только для неанонимной политики.
    /// </summary>
    /// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата обработчика.</typeparam>
    /// <param name="provider">Провайдер сервисов текущего scope.</param>
    /// <param name="next">Следующий этап: валидация с адаптером либо только адаптер.</param>
    /// <param name="policy">Политика, полученная один раз при регистрации сценария.</param>
    /// <returns>Декоратор авторизации поверх следующего этапа.</returns>
    /// <exception cref="InvalidOperationException">
    /// Политика требует аутентификацию или разрешения, но <see cref="IPermissionChecker"/> не зарегистрирован в контейнере.
    /// </exception>
    private static AuthorizationDecorator<TRequest, TResult> Authorize<TRequest, TResult>(
        IServiceProvider provider,
        IPipeline<TRequest, Result<TResult, PipelineError>> next,
        AuthorizationPolicy policy)
    {
        // Анонимная политика не требует регистрации checker-а и не резолвит его; защищённая получает зарегистрированный сервис.
        IPermissionChecker? permissionChecker = policy.IsAnonymous
            ? null
            : provider.GetService<IPermissionChecker>();

        // Конструктор декоратора отклоняет отсутствующий checker для защищённой политики понятной ошибкой конфигурации.
        return new AuthorizationDecorator<TRequest, TResult>(
            next,
            permissionChecker,
            policy);
    }

    /// <summary>
    /// Регистрирует scoped-валидатор запроса, не добавляя второй экземпляр того же типа реализации.
    /// </summary>
    /// <typeparam name="TRequest">Тип проверяемого запроса.</typeparam>
    /// <typeparam name="TValidator">Тип валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    private static IServiceCollection AddValidator<TRequest, TValidator>(IServiceCollection services)
        where TValidator : class, IValidator<TRequest>
    {
        // TryAddEnumerable сравнивает тип реализации и не дублирует один и тот же валидатор.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<TRequest>, TValidator>());

        // Возвращаем коллекцию для продолжения регистрации.
        return services;
    }

    /// <summary>
    /// Проверяет уникальность сценария и регистрирует его обработчик с закрытым ключом.
    /// </summary>
    /// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
    /// <typeparam name="TResult">Тип результата обработчика.</typeparam>
    /// <typeparam name="THandler">Реализация обработчика.</typeparam>
    /// <param name="services">Коллекция сервисов модуля.</param>
    /// <param name="contractType">Контракт обработчика команды или запроса.</param>
    /// <returns>Ключ для получения обработчика внутри фабрики конвейера.</returns>
    /// <exception cref="ArgumentNullException">Коллекция сервисов не задана.</exception>
    /// <exception cref="InvalidOperationException">Сценарий или обработчик уже зарегистрирован.</exception>
    private static object RegisterHandler<TRequest, TResult, THandler>(
        IServiceCollection services,
        Type contractType)
        where THandler : class
    {
        // При конфликте коллекция должна остаться в исходном состоянии.
        ArgumentNullException.ThrowIfNull(services);

        EnsurePipelineNotRegistered<TRequest, TResult>(services);

        EnsureHandlerContractNotRegistered(
            services,
            contractType,
            typeof(TRequest));

        EnsureHandlerNotRegistered<THandler>(services);

        // Обычное разрешение зависимостей должно предоставлять только собранный конвейер.
        object handlerKey = HandlerKey<TRequest, TResult>.Value;
        services.AddKeyedScoped<THandler>(handlerKey);

        return handlerKey;
    }

    /// <summary>
    /// Проверяет, что для запроса ещё не зарегистрирован новый, старый или прежний публичный контракт конвейера.
    /// </summary>
    /// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <exception cref="InvalidOperationException">
    /// Найдена существующая регистрация <see cref="IPipeline{TRequest, TResponse}"/> с новым, старым или прежним внешним результатом.
    /// </exception>
    private static void EnsurePipelineNotRegistered<TRequest, TResult>(IServiceCollection services)
    {
        // Ищем все три контракта одного сценария: новый Result<PipelineError>, старый Result<ValidationFailed> и прежний прямой результат.
        bool alreadyRegistered = services.Any(descriptor =>
            descriptor.ServiceType == typeof(IPipeline<TRequest, Result<TResult, PipelineError>>)
            || descriptor.ServiceType == typeof(IPipeline<TRequest, Result<TResult, ValidationFailed>>)
            || descriptor.ServiceType == typeof(IPipeline<TRequest, TResult>));

        if (alreadyRegistered)
        {
            // Явно сообщаем о конфликте вместо молчаливого выбора последней регистрации.
            throw new InvalidOperationException(
                $"Конвейер для {typeof(TRequest).Name} уже зарегистрирован. "
                + "Используйте один вид регистрации и добавляйте валидаторы через AddCommandValidator или AddQueryValidator.");
        }
    }

    /// <summary>
    /// Проверяет, что тип бизнес-обработчика ещё не зарегистрирован в коллекции сервисов.
    /// </summary>
    /// <typeparam name="THandler">Тип бизнес-обработчика.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <exception cref="InvalidOperationException">
    /// Найдена существующая регистрация <typeparamref name="THandler"/>, включая keyed-регистрацию.
    /// </exception>
    private static void EnsureHandlerNotRegistered<THandler>(IServiceCollection services)
    {
        // Повторный THandler под любым сервисным типом или через keyed-регистрацию создал бы второй экземпляр.
        bool handlerAlreadyRegistered = services.Any(descriptor =>
        {
            Type? implementationType = descriptor.IsKeyedService
                ? descriptor.KeyedImplementationType
                : descriptor.ImplementationType;

            return descriptor.ServiceType == typeof(THandler) || implementationType == typeof(THandler);
        });

        if (handlerAlreadyRegistered)
        {
            // Сообщаем о конфликте до изменения коллекции сервисов.
            throw new InvalidOperationException(
                $"Обработчик {typeof(THandler).Name} уже зарегистрирован в коллекции сервисов.");
        }
    }

    /// <summary>
    /// Проверяет, что публичный контракт обработчика сценария ещё не зарегистрирован в обход конвейера.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="contractType">Публичный интерфейс обработчика <c>ICommandHandler</c> или <c>IQueryHandler</c>.</param>
    /// <param name="requestType">Тип команды или запроса, для которого проверяется контракт.</param>
    /// <exception cref="InvalidOperationException">
    /// В коллекции уже есть регистрация публичного контракта обработчика для этого сценария.
    /// </exception>
    private static void EnsureHandlerContractNotRegistered(
        IServiceCollection services,
        Type contractType,
        Type requestType)
    {
        // Прежняя публичная регистрация позволила бы потребителю вызвать обработчик в обход авторизации, валидации и декораторов.
        if (services.Any(descriptor => descriptor.ServiceType == contractType))
        {
            // Не меняем коллекцию: явно требуем удалить обходной контракт и использовать IPipeline.
            throw new InvalidOperationException(
                $"Контракт {contractType.Name} для {requestType.Name} уже зарегистрирован напрямую. "
                + "Удалите публичную регистрацию обработчика и используйте IPipeline.");
        }
    }

    /// <summary>
    /// Хранит уникальный приватный ключ keyed-регистрации для каждой пары типа запроса и бизнес-результата.
    /// </summary>
    /// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
    private static class HandlerKey<TRequest, TResult>
    {
        /// <summary>
        /// Уникальный объект-ключ, недоступный вне фабрики регистрации.
        /// </summary>
        internal static readonly object Value = new();
    }
}
