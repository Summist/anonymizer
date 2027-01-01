using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;

using FluentValidation;
using FluentValidation.Results;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.BuildingBlocks.Tests.Pipeline;

/// <summary>
/// Бизнес-результат тестовой команды с двумя взаимоисключающими вариантами.
/// </summary>
public readonly union SampleResult(
    SampleResult.Accepted,
    SampleResult.Rejected)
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
/// Тестовая команда с одним строковым значением и бизнес-результатом <see cref="SampleResult"/>.
/// </summary>
public interface ISampleCommand : ICommand<SampleResult>
{
    /// <summary>
    /// Возвращает строковое значение команды, которое тестовый обработчик возвращает в успешном результате.
    /// </summary>
    string? Value { get; }
}

/// <summary>
/// Анонимная тестовая команда с одним строковым значением.
/// </summary>
/// <param name="Value">Проверяемое значение команды.</param>
[AllowAnonymous]
public sealed record SampleCommand(string? Value) : ISampleCommand;

/// <summary>
/// Анонимный тестовый запрос с одним строковым значением.
/// </summary>
/// <param name="Value">Проверяемое значение запроса.</param>
[AllowAnonymous]
public sealed record SampleQuery(string? Value) : IQuery<string>;

/// <summary>
/// Команда, требующая только подтверждённой личности.
/// </summary>
/// <param name="Value">Значение команды.</param>
[RequireAuthentication]
public sealed record AuthenticatedCommand(string? Value) : ISampleCommand;

/// <summary>
/// Команда, требующая подтверждённую личность и разрешение на чтение документов.
/// </summary>
/// <param name="Value">Значение команды.</param>
[RequirePermission("Documents.Read")]
public sealed record ReadDocumentsCommand(string? Value) : ISampleCommand;

/// <summary>
/// Команда, требующая подтверждённую личность и одновременно чтения и экспорта документов.
/// </summary>
/// <param name="Value">Значение команды.</param>
[RequirePermission("Documents.Read")]
[RequirePermission("Documents.Export")]
public sealed record ExportDocumentsCommand(string? Value) : ISampleCommand;

/// <summary>
/// Защищённый запрос, требующий подтверждённую личность и разрешение на чтение документов.
/// </summary>
/// <param name="Value">Значение запроса.</param>
[RequirePermission("Documents.Read")]
public sealed record ProtectedQuery(string? Value) : IQuery<string>;

/// <summary>
/// Базовый тип команды с разрешённым анонимным доступом: его политика не должна переходить наследникам.
/// </summary>
/// <param name="Value">Значение команды.</param>
[AllowAnonymous]
public record BaseSampleCommand(string? Value) : ISampleCommand;

/// <summary>
/// Наследник базовой анонимной команды с собственным требованием разрешения на чтение.
/// </summary>
/// <param name="Value">Значение команды.</param>
[RequirePermission("Documents.Read")]
public sealed record DerivedProtectedCommand(string? Value) : BaseSampleCommand(Value);

/// <summary>
/// Наследник базовой анонимной команды без собственной политики доступа.
/// </summary>
/// <param name="Value">Значение команды.</param>
public sealed record DerivedUnmarkedCommand(string? Value) : BaseSampleCommand(Value);

/// <summary>
/// Команда без атрибутов авторизации для проверки отказа по умолчанию при регистрации.
/// </summary>
/// <param name="Value">Значение команды.</param>
public sealed record UnmarkedCommand(string? Value) : ISampleCommand;

/// <summary>
/// Запрос без атрибутов авторизации для проверки отказа по умолчанию при регистрации.
/// </summary>
/// <param name="Value">Значение запроса.</param>
public sealed record UnmarkedQuery(string? Value) : IQuery<string>;

/// <summary>
/// Обработчик команды, записывающий переданные аргументы и возвращающий заданный результат.
/// </summary>
/// <typeparam name="TCommand">Тип команды.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
public sealed class DelegateCommandHandler<TCommand, TResult>
    : ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    private readonly Func<TCommand, CancellationToken, Task<TResult>> _handle;

    /// <summary>
    /// Создаёт тестовый обработчик с заданной функцией выполнения.
    /// </summary>
    /// <param name="handle">Функция, возвращающая результат или выбрасывающая исключение.</param>
    public DelegateCommandHandler(Func<TCommand, CancellationToken, Task<TResult>> handle)
    {
        // Сохраняем функцию, чтобы делегировать ей каждый вызов обработчика.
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
    public Task<TResult> HandleAsync(
        TCommand command,
        CancellationToken cancellationToken)
    {
        // Фиксируем вызов после фактического входа в бизнес-обработчик.
        CallCount++;
        LastRequest = command;
        LastToken = cancellationToken;

        // Делегируем поведение конкретному тестовому сценарию.
        return _handle(
            command,
            cancellationToken);
    }
}

/// <summary>
/// Обработчик запроса, записывающий переданные аргументы и возвращающий заданный результат.
/// </summary>
/// <typeparam name="TQuery">Тип запроса.</typeparam>
/// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
public sealed class DelegateQueryHandler<TQuery, TResult>
    : IQueryHandler<TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    private readonly Func<TQuery, CancellationToken, Task<TResult>> _handle;

    /// <summary>
    /// Создаёт тестовый обработчик запроса с заданной функцией выполнения.
    /// </summary>
    /// <param name="handle">Функция, возвращающая результат или выбрасывающая исключение.</param>
    public DelegateQueryHandler(Func<TQuery, CancellationToken, Task<TResult>> handle)
    {
        // Сохраняем функцию, чтобы делегировать ей каждый вызов обработчика запроса.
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
    public Task<TResult> HandleAsync(
        TQuery query,
        CancellationToken cancellationToken)
    {
        // Фиксируем вызов после фактического входа в бизнес-обработчик.
        CallCount++;
        LastRequest = query;
        LastToken = cancellationToken;

        // Делегируем поведение конкретному тестовому сценарию.
        return _handle(
            query,
            cancellationToken);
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
        // Сохраняем функцию, чтобы каждый вызов фиксировался и делегировался тестовому сценарию.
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
    public Task<TResponse> ExecuteAsync(
        TRequest request,
        CancellationToken cancellationToken)
    {
        // Считаем только реальные вызовы после успешных проверок предыдущих этапов.
        CallCount++;
        LastRequest = request;
        LastToken = cancellationToken;

        // Делегируем поведение конкретному тестовому сценарию.
        return _execute(
            request,
            cancellationToken);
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
            IEnumerable<ValidationFailure> failures = await validate(
                request,
                cancellationToken);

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
/// Валидатор защищённой команды чтения, записывающий факт проверки в общий журнал.
/// </summary>
public sealed class ReadDocumentsCommandValidator : AbstractValidator<ReadDocumentsCommand>
{
    /// <summary>
    /// Создаёт валидатор, который требует непустое значение и фиксирует проверку в журнале.
    /// </summary>
    /// <param name="trace">Общий журнал теста.</param>
    public ReadDocumentsCommandValidator(PipelineTrace trace)
    {
        // Custom выполняется всегда, поэтому журнал покажет проверку даже для невалидного значения.
        RuleFor(command => command.Value).Custom((value, context) =>
        {
            // Фиксируем вход в валидатор после успешной авторизации и до бизнес-обработчика.
            trace.Events.Add("validator");

            if (string.IsNullOrWhiteSpace(value))
            {
                // Пустое значение возвращает ошибку поля в общем формате FluentValidation.
                context.AddFailure(
                    "value",
                    "Укажите значение.");
            }
        });
    }
}

/// <summary>
/// Валидатор без правил для тестовых запросов, регистрация которых должна завершиться ошибкой политики.
/// </summary>
/// <typeparam name="TRequest">Тип проверяемого запроса.</typeparam>
public sealed class NoOpValidator<TRequest> : AbstractValidator<TRequest>;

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
    public static ValidationFailure Create(
        string propertyName,
        string message)
    {
        // Возвращаем ошибку без привязки к конкретному экземпляру валидатора.
        return new ValidationFailure(
            propertyName,
            message);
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
/// <typeparam name="TCommand">Тип тестовой команды со строковым значением.</typeparam>
public sealed class TraceSampleCommandHandler<TCommand> : ICommandHandler<TCommand, SampleResult>
    where TCommand : ISampleCommand
{
    private readonly PipelineTrace _trace;

    /// <summary>
    /// Создаёт обработчик, записывающий вызов в журнал.
    /// </summary>
    /// <param name="trace">Общий журнал теста.</param>
    public TraceSampleCommandHandler(PipelineTrace trace)
    {
        // Сохраняем журнал, в который обработчик добавит событие фактического выполнения.
        _trace = trace;
    }

    /// <summary>
    /// Записывает вызов обработчика и возвращает успешный бизнес-результат.
    /// </summary>
    /// <param name="command">Команда для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Бизнес-результат Accepted с исходным значением команды.</returns>
    public Task<SampleResult> HandleAsync(
        TCommand command,
        CancellationToken cancellationToken)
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
/// <typeparam name="TQuery">Тип тестового запроса.</typeparam>
public sealed class TraceSampleQueryHandler<TQuery> : IQueryHandler<TQuery, string>
    where TQuery : IQuery<string>
{
    private readonly PipelineTrace _trace;

    /// <summary>
    /// Создаёт обработчик запроса, записывающий вызов в журнал.
    /// </summary>
    /// <param name="trace">Общий журнал теста.</param>
    public TraceSampleQueryHandler(PipelineTrace trace)
    {
        // Сохраняем журнал, в который обработчик добавит событие фактического выполнения запроса.
        _trace = trace;
    }

    /// <summary>
    /// Записывает вызов обработчика и возвращает бизнес-ответ.
    /// </summary>
    /// <param name="query">Запрос для выполнения.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Строковый бизнес-результат выполненного запроса.</returns>
    public Task<string> HandleAsync(
        TQuery query,
        CancellationToken cancellationToken)
    {
        // Фиксируем фактическое выполнение бизнес-обработчика запроса в журнале.
        _trace.Events.Add("query-handler");

        return Task.FromResult("обработано");
    }
}

/// <summary>
/// Ручной двойник <see cref="IPermissionChecker"/>, управляемый тестом и записывающий порядок проверок.
/// </summary>
public sealed class FakePermissionChecker : IPermissionChecker
{
    private readonly HashSet<string> _grantedPermissions = new(StringComparer.Ordinal);
    private readonly List<string> _calls = [];
    private bool _isAuthenticated;

    /// <summary>
    /// Создаёт двойник с заданным состоянием аутентификации и назначенными разрешениями.
    /// </summary>
    /// <param name="isAuthenticated">Начальное значение, возвращаемое свойством <see cref="IsAuthenticated"/>.</param>
    /// <param name="grantedPermissions">Разрешения, которые двойник считает назначенными пользователю.</param>
    public FakePermissionChecker(
        bool isAuthenticated,
        params string[] grantedPermissions)
    {
        // Фиксируем стартовое состояние; тест может изменить признак аутентификации свойством до вызова конвейера.
        _isAuthenticated = isAuthenticated;

        foreach (string permission in grantedPermissions)
        {
            _grantedPermissions.Add(permission);
        }
    }

    /// <summary>
    /// Возвращает или задаёт признак подтверждённой личности, записывая каждое чтение как вызов checker-а.
    /// </summary>
    public bool IsAuthenticated
    {
        get
        {
            // Каждое чтение свойства — отдельный вызов checker-а со стороны декоратора.
            _calls.Add("IsAuthenticated");
            OnIsAuthenticated?.Invoke();

            if (IsAuthenticatedException is not null)
            {
                // Тестовый сбой проверки личности должен выйти наружу и не подмениться вариантом Unauthenticated.
                throw IsAuthenticatedException;
            }

            return _isAuthenticated;
        }
        set
        {
            // Позволяем тесту изменить состояние между вызовами одного зарегистрированного checker-а.
            _isAuthenticated = value;
        }
    }

    /// <summary>
    /// Возвращает или задаёт действие, выполняемое при чтении <see cref="IsAuthenticated"/>, например отмену токена.
    /// </summary>
    public Action? OnIsAuthenticated { get; set; }

    /// <summary>
    /// Возвращает или задаёт действие, выполняемое перед проверкой конкретного разрешения.
    /// </summary>
    public Action<string>? OnHasPermission { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при проверке личности вместо возврата значения.
    /// </summary>
    public Exception? IsAuthenticatedException { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое при проверке разрешения вместо возврата значения.
    /// </summary>
    public Exception? HasPermissionException { get; set; }

    /// <summary>
    /// Возвращает упорядоченный журнал вызовов checker-а: <c>IsAuthenticated</c> и <c>HasPermission:имя</c>.
    /// </summary>
    public IReadOnlyList<string> Calls => _calls;

    /// <summary>
    /// Записывает вызов и сообщает, назначено ли двойнику указанное разрешение.
    /// </summary>
    /// <param name="permission">Точное имя проверяемого разрешения.</param>
    /// <returns><see langword="true"/> для разрешения из исходного списка; иначе <see langword="false"/>.</returns>
    public bool HasPermission(string permission)
    {
        // Фиксируем точное имя разрешения и порядок обхода, чтобы проверить AND без чтения приватных полей.
        _calls.Add($"HasPermission:{permission}");
        OnHasPermission?.Invoke(permission);

        if (HasPermissionException is not null)
        {
            // Тестовый сбой проверки разрешения должен выйти наружу и не подмениться вариантом Forbidden.
            throw HasPermissionException;
        }

        return _grantedPermissions.Contains(permission);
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
    public TracePipelineDecorator(
        string name,
        IPipeline<TRequest, TResponse> next,
        PipelineTrace trace)
    {
        // Сохраняем имя события, следующий этап и журнал для записи входа и выхода.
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
    public async Task<TResponse> ExecuteAsync(
        TRequest request,
        CancellationToken cancellationToken)
    {
        // Фиксируем вход во внешний декоратор до вызова внутренних этапов.
        _trace.Events.Add($"{_name}:before");
        TResponse response = await _next.ExecuteAsync(
            request,
            cancellationToken).ConfigureAwait(false);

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
        // Регистрируем общий журнал, который читают тестовые обработчики, валидаторы и декораторы.
        services.AddSingleton<PipelineTrace>();

        return services;
    }
}
