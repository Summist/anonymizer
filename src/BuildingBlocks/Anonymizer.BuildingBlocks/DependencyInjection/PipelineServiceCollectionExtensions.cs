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
/// Централизованно регистрирует команды, запросы, валидаторы и необязательные внешние декораторы в <see cref="IServiceCollection"/>.
/// </summary>
/// <remarks>
/// Внутренний бизнес-обработчик регистрируется keyed под приватным ключом и доступен только фабрике конвейера.<br/>
/// Потребителям предоставляется единственный публичный контракт <see cref="IPipeline{TRequest, TResponse}"/>, поэтому<br/>
/// случайно получить невалидированный обработчик или промежуточный адаптер через контейнер нельзя.<br/>
/// Все методы ищут существующие регистрации явно и не применяют сканирование сборок или рефлексию.
/// </remarks>
public static class PipelineServiceCollectionExtensions
{
    /// <summary>
    /// Регистрирует невалидируемую команду с адаптером к <see cref="IPipeline{TRequest, TResponse}"/>.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата команды.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика команды.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх адаптера; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Для команды или типа обработчика уже зарегистрирован несовместимый конвейер.
    /// </exception>
    public static IServiceCollection AddCommandPipeline<TCommand, TResult, THandler>(
        this IServiceCollection services,
        Func<IServiceProvider, IPipeline<TCommand, TResult>, IPipeline<TCommand, TResult>>? decorate = null)
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        // Проверяем коллекцию до любых изменений, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Запрещаем повторную и смешанную регистрацию одного сценария или обработчика.
        EnsurePipelineNotRegistered<TCommand, TResult>(services);
        EnsureHandlerContractNotRegistered(
            services,
            typeof(ICommandHandler<TCommand, TResult>),
            typeof(TCommand));
        EnsureHandlerNotRegistered<THandler>(services);

        // Скрываем бизнес-обработчик под приватным ключом, доступным только фабрике конвейера.
        object handlerKey = HandlerKey<TCommand, TResult>.Value;
        services.AddKeyedScoped<THandler>(handlerKey);

        // Регистрируем единственный публичный контракт — адаптер с необязательными внешними декораторами.
        services.AddScoped<IPipeline<TCommand, TResult>>(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);
            IPipeline<TCommand, TResult> pipeline = new CommandHandlerAdapter<TCommand, TResult>(handler);

            // Внешний decorate применяется последним и потому выполняется первым.
            return decorate is null ? pipeline : decorate(provider, pipeline);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Регистрирует невалидируемый запрос с адаптером к <see cref="IPipeline{TRequest, TResponse}"/>.
    /// </summary>
    /// <typeparam name="TQuery">Тип запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика запроса.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх адаптера; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Для запроса или типа обработчика уже зарегистрирован несовместимый конвейер.
    /// </exception>
    public static IServiceCollection AddQueryPipeline<TQuery, TResult, THandler>(
        this IServiceCollection services,
        Func<IServiceProvider, IPipeline<TQuery, TResult>, IPipeline<TQuery, TResult>>? decorate = null)
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
    {
        // Проверяем коллекцию до любых изменений, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Запрещаем повторную и смешанную регистрацию одного сценария или обработчика.
        EnsurePipelineNotRegistered<TQuery, TResult>(services);
        EnsureHandlerContractNotRegistered(
            services,
            typeof(IQueryHandler<TQuery, TResult>),
            typeof(TQuery));
        EnsureHandlerNotRegistered<THandler>(services);

        // Скрываем бизнес-обработчик под приватным ключом, доступным только фабрике конвейера.
        object handlerKey = HandlerKey<TQuery, TResult>.Value;
        services.AddKeyedScoped<THandler>(handlerKey);

        // Регистрируем единственный публичный контракт — адаптер без валидационной обёртки.
        services.AddScoped<IPipeline<TQuery, TResult>>(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);
            IPipeline<TQuery, TResult> pipeline = new QueryHandlerAdapter<TQuery, TResult>(handler);

            // Внешний decorate применяется последним и потому выполняется первым.
            return decorate is null ? pipeline : decorate(provider, pipeline);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Регистрирует валидируемую команду: валидатор, адаптер к внешнему <see cref="Result{TValue, TError}"/> и <see cref="ValidationDecorator{TRequest, TResult}"/>.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата команды.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика команды.</typeparam>
    /// <typeparam name="TValidator">Тип основного валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх валидации; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Для команды или типа обработчика уже зарегистрирован несовместимый конвейер.
    /// </exception>
    public static IServiceCollection AddValidatedCommandPipeline<TCommand, TResult, THandler, TValidator>(
        this IServiceCollection services,
        Func<IServiceProvider,
            IPipeline<TCommand, Result<TResult, ValidationFailed>>,
            IPipeline<TCommand, Result<TResult, ValidationFailed>>>? decorate = null)
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
        where TValidator : class, IValidator<TCommand>
    {
        // Проверяем коллекцию до любых изменений, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Запрещаем повторную и смешанную регистрацию одного сценария или обработчика.
        EnsurePipelineNotRegistered<TCommand, TResult>(services);
        EnsureHandlerContractNotRegistered(
            services,
            typeof(ICommandHandler<TCommand, TResult>),
            typeof(TCommand));
        EnsureHandlerNotRegistered<THandler>(services);

        // Основной валидатор регистрируется как scoped; повтор того же типа не создаёт дубликат.
        AddCommandValidator<TCommand, TValidator>(services);

        // Скрываем бизнес-обработчик под приватным ключом, доступным только фабрике конвейера.
        object handlerKey = HandlerKey<TCommand, TResult>.Value;
        services.AddKeyedScoped<THandler>(handlerKey);

        // Собираем цепочку: внешние декораторы → ValidationDecorator → типизированный адаптер → handler.
        services.AddScoped<IPipeline<TCommand, Result<TResult, ValidationFailed>>>(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);
            IPipeline<TCommand, Result<TResult, ValidationFailed>> pipeline =
                new ValidatedCommandHandlerAdapter<TCommand, TResult>(handler);
            IPipeline<TCommand, Result<TResult, ValidationFailed>> validation =
                new ValidationDecorator<TCommand, TResult>(
                    pipeline,
                    provider.GetServices<IValidator<TCommand>>());

            // Внешний decorate применяется последним и потому выполняется первым.
            return decorate is null ? validation : decorate(provider, validation);
        });

        // Возвращаем коллекцию для цепочки дальнейших регистраций.
        return services;
    }

    /// <summary>
    /// Регистрирует валидируемый запрос: валидатор, адаптер к внешнему <see cref="Result{TValue, TError}"/> и <see cref="ValidationDecorator{TRequest, TResult}"/>.
    /// </summary>
    /// <typeparam name="TQuery">Тип запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата запроса.</typeparam>
    /// <typeparam name="THandler">Тип бизнес-обработчика запроса.</typeparam>
    /// <typeparam name="TValidator">Тип основного валидатора FluentValidation.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <param name="decorate">
    /// Необязательная фабрика внешних декораторов поверх валидации; внешний декоратор вызывается первым.
    /// </param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Для запроса или типа обработчика уже зарегистрирован несовместимый конвейер.
    /// </exception>
    public static IServiceCollection AddValidatedQueryPipeline<TQuery, TResult, THandler, TValidator>(
        this IServiceCollection services,
        Func<IServiceProvider,
            IPipeline<TQuery, Result<TResult, ValidationFailed>>,
            IPipeline<TQuery, Result<TResult, ValidationFailed>>>? decorate = null)
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
        where TValidator : class, IValidator<TQuery>
    {
        // Проверяем коллекцию до любых изменений, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Запрещаем повторную и смешанную регистрацию одного сценария или обработчика.
        EnsurePipelineNotRegistered<TQuery, TResult>(services);
        EnsureHandlerContractNotRegistered(
            services,
            typeof(IQueryHandler<TQuery, TResult>),
            typeof(TQuery));
        EnsureHandlerNotRegistered<THandler>(services);

        // Основной валидатор регистрируется как scoped; повтор того же типа не создаёт дубликат.
        AddQueryValidator<TQuery, TValidator>(services);

        // Скрываем бизнес-обработчик под приватным ключом, доступным только фабрике конвейера.
        object handlerKey = HandlerKey<TQuery, TResult>.Value;
        services.AddKeyedScoped<THandler>(handlerKey);

        // Собираем цепочку: внешние декораторы → ValidationDecorator → типизированный адаптер → handler.
        services.AddScoped<IPipeline<TQuery, Result<TResult, ValidationFailed>>>(provider =>
        {
            // Получаем keyed-обработчик, не выставляя его как обычную зависимость контейнера.
            THandler handler = provider.GetRequiredKeyedService<THandler>(handlerKey);
            IPipeline<TQuery, Result<TResult, ValidationFailed>> pipeline =
                new ValidatedQueryHandlerAdapter<TQuery, TResult>(handler);
            IPipeline<TQuery, Result<TResult, ValidationFailed>> validation =
                new ValidationDecorator<TQuery, TResult>(
                    pipeline,
                    provider.GetServices<IValidator<TQuery>>());

            // Внешний decorate применяется последним и потому выполняется первым.
            return decorate is null ? validation : decorate(provider, validation);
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
    /// Проверяет, что для запроса ещё не зарегистрирован обычный или валидируемый конвейер.
    /// </summary>
    /// <typeparam name="TRequest">Тип команды или запроса.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <exception cref="InvalidOperationException">
    /// Найдена существующая регистрация <see cref="IPipeline{TRequest, TResponse}"/> для этого сценария.
    /// </exception>
    private static void EnsurePipelineNotRegistered<TRequest, TResult>(IServiceCollection services)
    {
        // Ищем оба допустимых внешних контракта одного бизнес-сценария: обычный и валидируемый.
        bool alreadyRegistered = services.Any(descriptor =>
            descriptor.ServiceType == typeof(IPipeline<TRequest, TResult>)
            || descriptor.ServiceType == typeof(IPipeline<TRequest, Result<TResult, ValidationFailed>>));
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
        // Прежняя публичная регистрация позволила бы потребителю вызвать обработчик в обход валидации и декораторов.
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
