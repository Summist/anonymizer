using Anonymizer.BuildingBlocks.Pipeline;

using FluentValidation;
using FluentValidation.Results;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.BuildingBlocks.Tests.Pipeline;

/// <summary>
/// Тестовая команда с одним строковым значением.
/// </summary>
/// <param name="Value">Проверяемое значение команды.</param>
public sealed record SampleCommand(string? Value) : Anonymizer.BuildingBlocks.CQRS.ICommand<SampleResult>;

/// <summary>
/// Бизнес-результат тестовой команды с двумя взаимоисключающими вариантами.
/// </summary>
public readonly union SampleResult(SampleResult.Accepted, SampleResult.Rejected)
{
    /// <summary>
    /// Успешный бизнес-вариант тестовой команды.
    /// </summary>
    /// <param name="Value">Принятое значение.</param>
    public sealed record Accepted(string Value);

    /// <summary>
    /// Бизнес-отказ тестовой команды, не являющийся ошибкой валидации.
    /// </summary>
    /// <param name="Reason">Внутренняя причина отказа.</param>
    public sealed record Rejected(string Reason);
}

/// <summary>
/// Тестовый запрос с одним строковым значением.
/// </summary>
/// <param name="Value">Проверяемое значение запроса.</param>
public sealed record SampleQuery(string? Value) : Anonymizer.BuildingBlocks.CQRS.IQuery<string>;

/// <summary>
/// Обработчик команды, записывающий переданные аргументы и возвращающий заданный результат.
/// </summary>
/// <typeparam name="TCommand">Тип команды.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
public sealed class DelegateCommandHandler<TCommand, TResult>
    : Anonymizer.BuildingBlocks.CQRS.ICommandHandler<TCommand, TResult>
    where TCommand : Anonymizer.BuildingBlocks.CQRS.ICommand<TResult>
{
    private readonly Func<TCommand, CancellationToken, Task<TResult>> _handle;

    /// <summary>
    /// Создаёт тестовый обработчик с заданной функцией выполнения.
    /// </summary>
    /// <param name="handle">Функция, возвращающая результат или выбрасывающая исключение.</param>
    public DelegateCommandHandler(Func<TCommand, CancellationToken, Task<TResult>> handle)
    {
        _handle = handle;
    }

    /// <summary>
    /// Возвращает количество вызовов обработчика.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает последнюю переданную команду или <see langword="null"/> до первого вызова.
    /// </summary>
    public TCommand? LastRequest { get; private set; }

    /// <summary>
    /// Возвращает последний переданный токен отмены.
    /// </summary>
    public CancellationToken LastToken { get; private set; }

    /// <summary>
    /// Записывает аргументы и делегирует выполнение заданной функции.
    /// </summary>
    /// <param name="command">Команда, переданная адаптером или декоратором.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с бизнес-результатом обработчика.</returns>
    public Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken)
    {
        // Фиксируем вызов после фактического входа в бизнес-обработчик.
        CallCount++;
        LastRequest = command;
        LastToken = cancellationToken;

        // Делегируем поведение конкретному тестовому сценарию.
        return _handle(command, cancellationToken);
    }
}

/// <summary>
/// Обработчик запроса, записывающий переданные аргументы и возвращающий заданный результат.
/// </summary>
/// <typeparam name="TQuery">Тип запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
public sealed class DelegateQueryHandler<TQuery, TResult>
    : Anonymizer.BuildingBlocks.CQRS.IQueryHandler<TQuery, TResult>
    where TQuery : Anonymizer.BuildingBlocks.CQRS.IQuery<TResult>
{
    private readonly Func<TQuery, CancellationToken, Task<TResult>> _handle;

    /// <summary>
    /// Создаёт тестовый обработчик запроса с заданной функцией выполнения.
    /// </summary>
    /// <param name="handle">Функция, возвращающая результат или выбрасывающая исключение.</param>
    public DelegateQueryHandler(Func<TQuery, CancellationToken, Task<TResult>> handle)
    {
        _handle = handle;
    }

    /// <summary>
    /// Возвращает количество вызовов обработчика.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает последний переданный запрос или <see langword="null"/> до первого вызова.
    /// </summary>
    public TQuery? LastRequest { get; private set; }

    /// <summary>
    /// Возвращает последний переданный токен отмены.
    /// </summary>
    public CancellationToken LastToken { get; private set; }

    /// <summary>
    /// Записывает аргументы и делегирует выполнение заданной функции.
    /// </summary>
    /// <param name="query">Запрос, переданный адаптером или декоратором.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с бизнес-результатом обработчика.</returns>
    public Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken)
    {
        // Фиксируем вызов после фактического входа в бизнес-обработчик.
        CallCount++;
        LastRequest = query;
        LastToken = cancellationToken;

        // Делегируем поведение конкретному тестовому сценарию.
        return _handle(query, cancellationToken);
    }
}

/// <summary>
/// Следующий элемент тестовой цепочки, записывающий аргументы и возвращающий заданный ответ.
/// </summary>
/// <typeparam name="TRequest">Тип запроса конвейера.</typeparam>
/// <typeparam name="TResponse">Тип ответа конвейера.</typeparam>
public sealed class RecordingPipeline<TRequest, TResponse> : IPipeline<TRequest, TResponse>
{
    private readonly Func<TRequest, CancellationToken, Task<TResponse>> _execute;

    /// <summary>
    /// Создаёт тестовый следующий элемент цепочки.
    /// </summary>
    /// <param name="execute">Функция, возвращающая ответ или выбрасывающая исключение.</param>
    public RecordingPipeline(Func<TRequest, CancellationToken, Task<TResponse>> execute)
    {
        _execute = execute;
    }

    /// <summary>
    /// Возвращает количество вызовов следующего элемента.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает последний переданный запрос или <see langword="null"/> до первого вызова.
    /// </summary>
    public TRequest? LastRequest { get; private set; }

    /// <summary>
    /// Возвращает последний переданный токен отмены.
    /// </summary>
    public CancellationToken LastToken { get; private set; }

    /// <summary>
    /// Записывает аргументы вызова и выполняет заданную функцию.
    /// </summary>
    /// <param name="request">Запрос, переданный декоратором.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с ответом следующего элемента.</returns>
    public Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken)
    {
        // Считаем только реальные вызовы после успешной валидации.
        CallCount++;
        LastRequest = request;
        LastToken = cancellationToken;

        // Делегируем поведение конкретному тестовому сценарию.
        return _execute(request, cancellationToken);
    }
}

/// <summary>
/// Валидатор FluentValidation с настраиваемым асинхронным поведением для проверки декоратора.
/// </summary>
/// <typeparam name="TRequest">Тип проверяемого запроса.</typeparam>
public sealed class DelegateValidator<TRequest> : AbstractValidator<TRequest>
{
    /// <summary>
    /// Создаёт валидатор с заданной функцией правил.
    /// </summary>
    /// <param name="validate">Функция, возвращающая ошибки или выбрасывающая исключение.</param>
    public DelegateValidator(Func<TRequest, CancellationToken, Task<IEnumerable<ValidationFailure>>> validate)
    {
        // Выполняем функцию внутри асинхронного правила, чтобы проверить передачу токена и исключений.
        RuleFor(request => request).CustomAsync(async (request, context, cancellationToken) =>
        {
            CallCount++;
            LastRequest = request;
            LastToken = cancellationToken;
            IEnumerable<ValidationFailure> failures = await validate(request, cancellationToken);
            foreach (ValidationFailure failure in failures)
            {
                context.AddFailure(failure);
            }
        });
    }

    /// <summary>
    /// Возвращает количество фактических запусков правила.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает последний проверенный запрос.
    /// </summary>
    public TRequest? LastRequest { get; private set; }

    /// <summary>
    /// Возвращает последний переданный токен отмены.
    /// </summary>
    public CancellationToken LastToken { get; private set; }
}

/// <summary>
/// Валидатор тестовой команды, требующий непустое значение.
/// </summary>
public sealed class RequiredSampleCommandValidator : AbstractValidator<SampleCommand>
{
    /// <summary>
    /// Создаёт валидатор с правилом обязательного значения.
    /// </summary>
    public RequiredSampleCommandValidator()
    {
        // Возвращаем ошибку для пустого значения с предсказуемым сообщением.
        RuleFor(command => command.Value)
            .NotEmpty()
            .WithMessage("Укажите значение.");
    }
}

/// <summary>
/// Валидатор тестового запроса, требующий непустое значение.
/// </summary>
public sealed class RequiredSampleQueryValidator : AbstractValidator<SampleQuery>
{
    /// <summary>
    /// Создаёт валидатор с правилом обязательного значения.
    /// </summary>
    public RequiredSampleQueryValidator()
    {
        // Возвращаем ошибку для пустого значения с предсказуемым сообщением.
        RuleFor(query => query.Value)
            .NotEmpty()
            .WithMessage("Укажите значение запроса.");
    }
}

/// <summary>
/// Вспомогательные методы подготовки тестовых ошибок валидации.
/// </summary>
public static class TestFailures
{
    /// <summary>
    /// Создаёт ошибку поля FluentValidation с заданным именем свойства и сообщением.
    /// </summary>
    /// <param name="propertyName">Имя свойства в терминах FluentValidation.</param>
    /// <param name="message">Текст ошибки.</param>
    /// <returns>Ошибка для возврата из тестового валидатора.</returns>
    public static ValidationFailure Create(string propertyName, string message)
    {
        // Возвращаем ошибку без привязки к конкретному экземпляру валидатора.
        return new ValidationFailure(propertyName, message);
    }
}

/// <summary>
/// Валидатор тестовой команды, ограничивающий длину значения десятью символами.
/// </summary>
public sealed class SampleCommandLengthValidator : AbstractValidator<SampleCommand>
{
    /// <summary>
    /// Создаёт валидатор максимальной длины значения тестовой команды.
    /// </summary>
    public SampleCommandLengthValidator()
    {
        // Возвращаем отдельную ошибку для слишком длинного значения.
        RuleFor(command => command.Value)
            .MaximumLength(10)
            .WithMessage("Значение слишком длинное.");
    }
}

/// <summary>
/// Валидатор тестовой команды, который отклоняет любой ввод для проверки агрегации ошибок.
/// </summary>
public sealed class AlwaysFailingSampleCommandValidator : AbstractValidator<SampleCommand>
{
    /// <summary>
    /// Создаёт валидатор, всегда возвращающий одну ошибку.
    /// </summary>
    public AlwaysFailingSampleCommandValidator()
    {
        // Правило намеренно не зависит от значения команды.
        RuleFor(command => command.Value)
            .Must(_ => false)
            .WithMessage("Всегда ошибка.");
    }
}

/// <summary>
/// Валидатор тестового запроса, ограничивающий длину значения десятью символами.
/// </summary>
public sealed class SampleQueryLengthValidator : AbstractValidator<SampleQuery>
{
    /// <summary>
    /// Создаёт валидатор максимальной длины значения тестового запроса.
    /// </summary>
    public SampleQueryLengthValidator()
    {
        // Возвращаем отдельную ошибку для слишком длинного значения запроса.
        RuleFor(query => query.Value)
            .MaximumLength(10)
            .WithMessage("Значение запроса слишком длинное.");
    }
}

/// <summary>
/// Общий журнал событий тестовой цепочки конвейера.
/// </summary>
public sealed class PipelineTrace
{
    /// <summary>
    /// Возвращает упорядоченный список событий выполнения.
    /// </summary>
    public List<string> Events { get; } = [];
}

/// <summary>
/// Бизнес-обработчик тестовой команды, записывающий факт вызова в общий журнал.
/// </summary>
public sealed class TraceCommandHandler : Anonymizer.BuildingBlocks.CQRS.ICommandHandler<SampleCommand, SampleResult>
{
    private readonly PipelineTrace _trace;

    /// <summary>
    /// Создаёт обработчик, записывающий вызов в журнал.
    /// </summary>
    /// <param name="trace">Общий журнал теста.</param>
    public TraceCommandHandler(PipelineTrace trace)
    {
        _trace = trace;
    }

    /// <summary>
    /// Записывает вызов обработчика и возвращает успешный бизнес-результат.
    /// </summary>
    /// <param name="command">Команда для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Бизнес-результат Accepted с исходным значением команды.</returns>
    public Task<SampleResult> HandleAsync(SampleCommand command, CancellationToken cancellationToken)
    {
        // Фиксируем фактическое выполнение бизнес-обработчика в журнале.
        _trace.Events.Add("handler");
        SampleResult result = new SampleResult.Accepted(command.Value ?? string.Empty);
        return Task.FromResult(result);
    }
}

/// <summary>
/// Бизнес-обработчик тестового запроса, записывающий факт вызова в общий журнал.
/// </summary>
public sealed class TraceQueryHandler : Anonymizer.BuildingBlocks.CQRS.IQueryHandler<SampleQuery, string>
{
    private readonly PipelineTrace _trace;

    /// <summary>
    /// Создаёт обработчик запроса, записывающий вызов в журнал.
    /// </summary>
    /// <param name="trace">Общий журнал теста.</param>
    public TraceQueryHandler(PipelineTrace trace)
    {
        _trace = trace;
    }

    /// <summary>
    /// Записывает вызов обработчика и возвращает бизнес-ответ.
    /// </summary>
    /// <param name="query">Запрос для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Строковый бизнес-результат выполненного запроса.</returns>
    public Task<string> HandleAsync(SampleQuery query, CancellationToken cancellationToken)
    {
        // Фиксируем фактическое выполнение бизнес-обработчика в журнале.
        _trace.Events.Add("query-handler");
        return Task.FromResult("обработано");
    }
}

/// <summary>
/// Тестовый внешний декоратор, записывающий вход и выход в общий журнал.
/// </summary>
/// <typeparam name="TRequest">Тип запроса конвейера.</typeparam>
/// <typeparam name="TResponse">Тип ответа конвейера.</typeparam>
public sealed class TracePipelineDecorator<TRequest, TResponse> : IPipeline<TRequest, TResponse>
{
    private readonly string _name;
    private readonly IPipeline<TRequest, TResponse> _next;
    private readonly PipelineTrace _trace;

    /// <summary>
    /// Создаёт записывающий декоратор поверх следующего этапа цепочки.
    /// </summary>
    /// <param name="name">Имя события декоратора.</param>
    /// <param name="next">Следующий этап конвейера.</param>
    /// <param name="trace">Общий журнал теста.</param>
    public TracePipelineDecorator(string name, IPipeline<TRequest, TResponse> next, PipelineTrace trace)
    {
        _name = name;
        _next = next;
        _trace = trace;
    }

    /// <summary>
    /// Записывает вход, вызывает следующий этап и записывает выход в журнал.
    /// </summary>
    /// <param name="request">Запрос конвейера.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Результат следующего этапа без изменений.</returns>
    public async Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken)
    {
        // Фиксируем вход во внешний декоратор до вызова внутренних этапов.
        _trace.Events.Add($"{_name}:before");
        TResponse response = await _next.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);

        // Фиксируем нормальное завершение после возврата внутреннего результата.
        _trace.Events.Add($"{_name}:after");
        return response;
    }
}

/// <summary>
/// Регистрирует общий тестовый журнал для DI-тестов конвейера.
/// </summary>
public static class PipelineTestRegistration
{
    /// <summary>
    /// Добавляет общий журнал событий тестового конвейера.
    /// </summary>
    /// <param name="services">Коллекция сервисов тестового контейнера.</param>
    /// <returns>Та же коллекция сервисов.</returns>
    public static IServiceCollection AddPipelineTrace(this IServiceCollection services)
    {
        // Регистрируем общий журнал, который читают тестовые обработчики и декораторы.
        services.AddSingleton<PipelineTrace>();
        return services;
    }
}
