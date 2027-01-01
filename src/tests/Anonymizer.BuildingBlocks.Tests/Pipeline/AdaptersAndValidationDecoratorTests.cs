using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;

using FluentValidation.Results;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Pipeline;

/// <summary>
/// Проверяет адаптеры обработчиков и единый декоратор валидации для команд и запросов.
/// </summary>
public sealed class AdaptersAndValidationDecoratorTests
{
    /// <summary>
    /// Проверяет, что адаптер команды передаёт исходный запрос и токен и помещает бизнес-результат в успешный внешний Result.
    /// </summary>
    [Fact]
    public async Task CommandHandlerAdapter_ExecuteAsync_PassesRequestAndTokenAndReturnsSuccessWithSameBusinessResult()
    {
        // Создаём бизнес-результат и фиксируем исходный запрос тестовой команды.
        var businessResult = new SampleResult.Accepted("готово");
        var request = new SampleCommand("исходное значение");
        using var cancellation = new CancellationTokenSource();
        var handler = new DelegateCommandHandler<SampleCommand, SampleResult>(
            (_, _) => Task.FromResult<SampleResult>(businessResult));
        var adapter = new CommandHandlerAdapter<SampleCommand, SampleResult>(handler);

        // Выполняем команду через адаптер с отдельным токеном отмены.
        Result<SampleResult, PipelineError> result = await adapter.ExecuteAsync(
            request,
            cancellation.Token);

        // Адаптер передаёт аргументы без изменений и помещает тот же бизнес-объект в успешный внешний вариант.
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal(businessResult, accepted);
        Assert.Equal("готово", accepted.Value);
        Assert.Equal(1, handler.CallCount);
        Assert.Same(request, handler.LastRequest);
        Assert.Equal(cancellation.Token, handler.LastToken);
    }

    /// <summary>
    /// Проверяет, что бизнес-отказ остаётся внутри бизнес-union успешного внешнего Result и не становится ошибкой конвейера.
    /// </summary>
    [Fact]
    public async Task CommandHandlerAdapter_BusinessRejected_ReturnsSuccessWithRejectionVariant()
    {
        // Возвращаем бизнес-отказ, который не является ни ValidationFailed, ни отказом авторизации.
        var businessResult = new SampleResult.Rejected("бизнес-причина");
        var handler = new DelegateCommandHandler<SampleCommand, SampleResult>(
            (_, _) => Task.FromResult<SampleResult>(businessResult));
        var adapter = new CommandHandlerAdapter<SampleCommand, SampleResult>(handler);

        // Бизнес-отказ должен находиться во внутреннем union успешного внешнего результата.
        Result<SampleResult, PipelineError> result =
            await adapter.ExecuteAsync(
                new SampleCommand("значение"),
                CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Rejected rejected = Assert.IsType<SampleResult.Rejected>(business.Value);

        // Проверяем сохранение бизнес-объекта и текста причины без преобразования в PipelineError.
        Assert.Equal(businessResult, rejected);
        Assert.Equal("бизнес-причина", rejected.Reason);
    }

    /// <summary>
    /// Проверяет, что техническое исключение обработчика команды пробрасывается адаптером без подмены результатом.
    /// </summary>
    [Fact]
    public async Task CommandHandlerAdapter_HandlerThrows_PropagatesSameException()
    {
        // Создаём конкретное исключение и обработчик, который его выбрасывает.
        var exception = new InvalidOperationException("Сбой обработчика.");
        var handler = new DelegateCommandHandler<SampleCommand, SampleResult>(
            (_, _) => Task.FromException<SampleResult>(exception));
        var adapter = new CommandHandlerAdapter<SampleCommand, SampleResult>(handler);

        // Адаптер не перехватывает технические сбои и не превращает их в PipelineError.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => adapter.ExecuteAsync(
                new SampleCommand("значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(1, handler.CallCount);
    }

    /// <summary>
    /// Проверяет, что адаптер команды отклоняет отсутствующий запрос до вызова обработчика.
    /// </summary>
    [Fact]
    public async Task CommandHandlerAdapter_NullRequest_ThrowsArgumentNullExceptionWithoutCallingHandler()
    {
        // Создаём исправный обработчик и передаём null вместо команды.
        var handler = new DelegateCommandHandler<SampleCommand, SampleResult>(
            (_, _) => Task.FromResult<SampleResult>(new SampleResult.Accepted("не должен использоваться")));
        var adapter = new CommandHandlerAdapter<SampleCommand, SampleResult>(handler);

        // Ожидаем ArgumentNullException до любых обращений к обработчику.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => adapter.ExecuteAsync(
                null!,
                CancellationToken.None));

        Assert.Equal("request", exception.ParamName);
        Assert.Equal(0, handler.CallCount);
    }

    /// <summary>
    /// Проверяет, что адаптер запроса передаёт запрос и токен и помещает бизнес-ответ в успешный внешний Result.
    /// </summary>
    [Fact]
    public async Task QueryHandlerAdapter_ExecuteAsync_PassesQueryAndTokenAndReturnsSuccessWithSameBusinessResult()
    {
        // Создаём запрос и обработчик, возвращающий строковый бизнес-результат.
        var query = new SampleQuery("текущий пользователь");
        using var cancellation = new CancellationTokenSource();
        var handler = new DelegateQueryHandler<SampleQuery, string>(
            (_, _) => Task.FromResult("бизнес-ответ"));
        var adapter = new QueryHandlerAdapter<SampleQuery, string>(handler);

        // Выполняем запрос через адаптер.
        Result<string, PipelineError> result = await adapter.ExecuteAsync(
            query,
            cancellation.Token);

        // Строка находится в успешном варианте внешнего Result, а аргументы вызова сохранены.
        Assert.Equal("бизнес-ответ", Assert.IsType<string>(result.Value));
        Assert.Equal(1, handler.CallCount);
        Assert.Same(query, handler.LastRequest);
        Assert.Equal(cancellation.Token, handler.LastToken);
    }

    /// <summary>
    /// Проверяет, что техническое исключение обработчика запроса пробрасывается адаптером без подмены результатом.
    /// </summary>
    [Fact]
    public async Task QueryHandlerAdapter_HandlerThrows_PropagatesSameException()
    {
        // Создаём конкретное исключение и обработчик запроса, который его выбрасывает.
        var exception = new InvalidOperationException("Сбой обработчика запроса.");
        var handler = new DelegateQueryHandler<SampleQuery, string>(
            (_, _) => Task.FromException<string>(exception));
        var adapter = new QueryHandlerAdapter<SampleQuery, string>(handler);

        // Адаптер не перехватывает исключение и не превращает его в ошибку конвейера.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => adapter.ExecuteAsync(
                new SampleQuery("значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(1, handler.CallCount);
    }

    /// <summary>
    /// Проверяет, что адаптер запроса отклоняет отсутствующий запрос до вызова обработчика.
    /// </summary>
    [Fact]
    public async Task QueryHandlerAdapter_NullRequest_ThrowsArgumentNullExceptionWithoutCallingHandler()
    {
        // Создаём исправный обработчик и передаём null вместо запроса.
        var handler = new DelegateQueryHandler<SampleQuery, string>(
            (_, _) => Task.FromResult("не должен использоваться"));
        var adapter = new QueryHandlerAdapter<SampleQuery, string>(handler);

        // Ожидаем ArgumentNullException до любых обращений к обработчику.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => adapter.ExecuteAsync(
                null!,
                CancellationToken.None));

        Assert.Equal("request", exception.ParamName);
        Assert.Equal(0, handler.CallCount);
    }

    /// <summary>
    /// Проверяет, что декоратор возвращает неизменённый бизнес-результат после успешной валидации.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_ValidCommand_CallsEveryValidatorAndNextOnceWithSameArguments()
    {
        // Создаём два реальных валидатора FluentValidation и следующий элемент с бизнес-результатом.
        var firstValidator = new RequiredSampleCommandValidator();
        var secondValidator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromResult<IEnumerable<ValidationFailure>>([]));
        var businessResult = new SampleResult.Accepted("принято");
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("принято")));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [firstValidator, secondValidator]);
        var request = new SampleCommand("валидное значение");
        using var cancellation = new CancellationTokenSource();

        // Выполняем команду с отдельным токеном, чтобы проверить его передачу на всех этапах.
        Result<SampleResult, PipelineError> outer =
            await decorator.ExecuteAsync(
                request,
                cancellation.Token);

        // Декоратор сохраняет бизнес-результат и передаёт следующий элемент ровно один раз.
        SampleResult business = Assert.IsType<SampleResult>(outer.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal(businessResult, accepted);
        Assert.Equal("принято", accepted.Value);
        Assert.Equal(1, secondValidator.CallCount);
        Assert.Same(request, secondValidator.LastRequest);
        Assert.Equal(cancellation.Token, secondValidator.LastToken);
        Assert.Equal(1, next.CallCount);
        Assert.Same(request, next.LastRequest);
        Assert.Equal(cancellation.Token, next.LastToken);
    }

    /// <summary>
    /// Проверяет, что после успешной валидации любой результат следующего этапа возвращается без изменений.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_ValidCommandAndNextReturnsPipelineError_ReturnsNextResultUnchanged()
    {
        // Следующий этап возвращает отказ авторизации, который не является ошибкой валидации.
        var validator = new RequiredSampleCommandValidator();
        PipelineError expectedError = new Forbidden();
        Result<SampleResult, PipelineError> expected = expectedError;
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(expected));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);

        // Декоратор не перехватывает и не пересобирает результат следующего этапа.
        Result<SampleResult, PipelineError> outer =
            await decorator.ExecuteAsync(
                new SampleCommand("валидное значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        Forbidden forbidden = Assert.IsType<Forbidden>(error.Value);

        Assert.NotNull(forbidden);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что декоратор возвращает PipelineError с ValidationFailed и не вызывает следующий элемент при ошибке.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_InvalidCommand_ReturnsValidationFailedWithoutCallingNext()
    {
        // Значение null нарушает обязательность поля, а следующий элемент фиксирует ошибочный вызов.
        var validator = new RequiredSampleCommandValidator();
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);

        // Выполняем невалидную команду.
        Result<SampleResult, PipelineError> outer =
            await decorator.ExecuteAsync(
                new SampleCommand(null),
                CancellationToken.None);

        // Ошибка находится во внешнем Result как PipelineError с вариантом ValidationFailed; следующий элемент не вызван.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(failed.Errors);

        Assert.Equal("value", fieldError.Field);
        Assert.Equal("Укажите значение.", fieldError.Message);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что несколько валидаторов выполняются все и сохраняют несколько ошибок в порядке регистрации.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_MultipleValidatorsWithErrors_AggregatesAllErrorsInOrder()
    {
        // Первый валидатор возвращает две ошибки, второй — одну; следующий элемент не должен вызываться.
        var firstValidator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromResult<IEnumerable<ValidationFailure>>(
            [
                TestFailures.Create(
                    "Value",
                    "Первая ошибка."),
                TestFailures.Create(
                    "OtherValue",
                    "Вторая ошибка.")
            ]));
        var secondValidator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromResult<IEnumerable<ValidationFailure>>(
            [
                TestFailures.Create(
                    "Value",
                    "Третья ошибка.")
            ]));
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [firstValidator, secondValidator]);

        // Выполняем команду: оба валидатора должны быть вызваны ровно по одному разу.
        Result<SampleResult, PipelineError> outer =
            await decorator.ExecuteAsync(
                new SampleCommand("значение"),
                CancellationToken.None);

        // Извлекаем ValidationFailed из PipelineError и проверяем порядок ошибок, camelCase и сообщения без потерь.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Collection(
            failed.Errors,
            failure =>
            {
                Assert.Equal("value", failure.Field);
                Assert.Equal("Первая ошибка.", failure.Message);
            },
            failure =>
            {
                Assert.Equal("otherValue", failure.Field);
                Assert.Equal("Вторая ошибка.", failure.Message);
            },
            failure =>
            {
                Assert.Equal("value", failure.Field);
                Assert.Equal("Третья ошибка.", failure.Message);
            });
        Assert.Equal(1, firstValidator.CallCount);
        Assert.Equal(1, secondValidator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что декоратор с нулём валидаторов отклоняет конфигурацию до вызова следующего элемента.
    /// </summary>
    [Fact]
    public void ValidationDecorator_NoValidators_ThrowsInvalidOperationException()
    {
        // Создаём следующий элемент и пустую коллекцию валидаторов.
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("не должен использоваться")));

        // Декоратор не должен молча пропускать валидируемую операцию без проверок.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => new ValidationDecorator<SampleCommand, SampleResult>(
                next,
                []));

        Assert.Contains(nameof(SampleCommand), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, что предотменённый токен останавливает выполнение до валидаторов и следующего элемента.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_PreCanceledToken_ThrowsWithoutCallingValidatorOrNext()
    {
        // Создаём валидатор и следующий элемент, оба считающие обращения.
        var validator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromResult<IEnumerable<ValidationFailure>>([]));
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("не должен использоваться")));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Отменённый вызов должен завершиться штатным OperationCanceledException.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new SampleCommand("значение"),
                cancellation.Token));

        // Ни один участник цепочки не должен быть вызван.
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(0, validator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение валидатора пробрасывается без вызова следующего элемента.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_ValidatorThrows_PropagatesSameExceptionWithoutCallingNext()
    {
        // Валидатор выбрасывает конкретное техническое исключение вместо возврата ошибки.
        var exception = new InvalidOperationException("Сбой валидатора.");
        var validator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromException<IEnumerable<ValidationFailure>>(exception));
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);

        // Исключение должно выйти наружу без подмены PipelineError.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => decorator.ExecuteAsync(
                new SampleCommand("значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(1, validator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение следующего элемента после успешной валидации пробрасывается без изменений.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_NextThrows_PropagatesSameException()
    {
        // Валидатор проходит, а следующий элемент выбрасывает техническое исключение.
        var exception = new InvalidOperationException("Сбой обработчика.");
        var validator = new RequiredSampleCommandValidator();
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromException<Result<SampleResult, PipelineError>>(exception));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);

        // Декоратор не перехватывает исключения следующего элемента.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => decorator.ExecuteAsync(
                new SampleCommand("валидное значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что декоратор отклоняет отсутствующий запрос до вызова валидаторов и следующего элемента.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_NullRequest_ThrowsArgumentNullExceptionWithoutCallingParticipants()
    {
        // Создаём исправный декоратор и передаём null вместо запроса.
        var validator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromResult<IEnumerable<ValidationFailure>>([]));
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("не должен использоваться")));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);

        // Ожидаем ArgumentNullException до любых обращений к участникам.
        ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => decorator.ExecuteAsync(
                null!,
                CancellationToken.None));

        Assert.Equal("request", exception.ParamName);
        Assert.Equal(0, validator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что конструктор декоратора отклоняет отсутствующий следующий элемент и коллекцию валидаторов.
    /// </summary>
    [Fact]
    public void ValidationDecorator_NullConstructorDependencies_ThrowArgumentNullException()
    {
        // Создаём корректный следующий элемент для проверки второго аргумента.
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("значение")));

        // Обе зависимости обязательны и проверяются отдельно.
        ArgumentNullException missingNext = Assert.Throws<ArgumentNullException>(
            () => new ValidationDecorator<SampleCommand, SampleResult>(
                null!,
                [new RequiredSampleCommandValidator()]));
        ArgumentNullException missingValidators = Assert.Throws<ArgumentNullException>(
            () => new ValidationDecorator<SampleCommand, SampleResult>(
                next,
                null!));

        Assert.Equal("next", missingNext.ParamName);
        Assert.Equal("validators", missingValidators.ParamName);
    }

    /// <summary>
    /// Проверяет единый декоратор на запросе: валидный запрос доходит до следующего элемента с тем же токеном.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_ValidQuery_PassesQueryAndTokenToNext()
    {
        // Создаём реальный валидатор запроса и следующий элемент, возвращающий бизнес-ответ.
        var validator = new RequiredSampleQueryValidator();
        var next = new RecordingPipeline<SampleQuery, Result<string, PipelineError>>(
            (_, _) => Task.FromResult<Result<string, PipelineError>>("ответ"));
        var decorator = new ValidationDecorator<SampleQuery, string>(
            next,
            [validator]);
        var query = new SampleQuery("значение запроса");
        using var cancellation = new CancellationTokenSource();

        // Выполняем запрос через тот же класс декоратора.
        Result<string, PipelineError> outer = await decorator.ExecuteAsync(
            query,
            cancellation.Token);

        // Успешный внешний Result содержит строку, а следующий элемент получает исходный запрос и токен.
        Assert.Equal("ответ", Assert.IsType<string>(outer.Value));
        Assert.Equal(1, next.CallCount);
        Assert.Same(query, next.LastRequest);
        Assert.Equal(cancellation.Token, next.LastToken);
    }

    /// <summary>
    /// Проверяет единый декоратор на невалидном запросе: ошибка возвращается как PipelineError с ValidationFailed.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_InvalidQuery_ReturnsValidationFailedWithoutCallingNext()
    {
        // Пустое значение запроса нарушает обязательность поля.
        var next = new RecordingPipeline<SampleQuery, Result<string, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleQuery, string>(
            next,
            [new RequiredSampleQueryValidator()]);

        // Ожидаем внешний PipelineError с вложенным ValidationFailed и именем поля в camelCase.
        Result<string, PipelineError> outer =
            await decorator.ExecuteAsync(
                new SampleQuery(null),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);
        FieldError fieldError = Assert.Single(failed.Errors);

        Assert.Equal("value", fieldError.Field);
        Assert.Equal("Укажите значение запроса.", fieldError.Message);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена внутри асинхронного валидатора запроса пробрасывается без преобразования в ошибку.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_QueryValidatorCancellation_PropagatesSameExceptionWithoutCallingNext()
    {
        // Валидатор запроса выбрасывает отмену после начала асинхронной проверки.
        var cancellation = new OperationCanceledException("Отмена валидации запроса.");
        var validator = new DelegateValidator<SampleQuery>(
            (_, _) => Task.FromException<IEnumerable<ValidationFailure>>(cancellation));
        var next = new RecordingPipeline<SampleQuery, Result<string, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleQuery, string>(
            next,
            [validator]);

        // Отмена не считается ошибкой валидации и выходит тем же исключением.
        OperationCanceledException thrown = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new SampleQuery("значение"),
                CancellationToken.None));

        Assert.Same(cancellation, thrown);
        Assert.Equal(1, validator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена в последнем валидаторе имеет приоритет над результатом проверки.
    /// </summary>
    /// <param name="hasError">Возвращает ли валидатор ошибку одновременно с отменой.</param>
    /// <returns>Задача проверки отмены без вызова следующего этапа.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidationDecorator_LastValidatorCancelsTokenWithoutThrowing_StopsBeforeNext(bool hasError)
    {
        // Один и тот же сигнал отмены должен наблюдаться при обоих исходах валидации.
        using var cancellation = new CancellationTokenSource();
        var validator = new DelegateValidator<SampleCommand>((_, _) =>
        {
            cancellation.Cancel();

            return Task.FromResult<IEnumerable<ValidationFailure>>(
                hasError ? [TestFailures.Create(
                    "Value",
                    "Некорректное значение.")] : []);
        });
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [validator]);

        // Декоратор обязан проверить отмену после валидации и не пропустить запрос в бизнес-обработчик.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new SampleCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(1, validator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена токена первым успешным валидатором не запускает следующие валидаторы.
    /// </summary>
    [Fact]
    public async Task ValidationDecorator_ValidatorCancelsTokenWithMoreValidators_StopsBeforeFollowingValidator()
    {
        // Первый валидатор отменяет токен, второй фиксирует ошибочный запуск.
        using var cancellation = new CancellationTokenSource();
        var firstValidator = new DelegateValidator<SampleCommand>((_, _) =>
        {
            cancellation.Cancel();

            return Task.FromResult<IEnumerable<ValidationFailure>>([]);
        });
        var secondValidator = new DelegateValidator<SampleCommand>(
            (_, _) => Task.FromResult<IEnumerable<ValidationFailure>>([]));
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий элемент не должен вызываться."));
        var decorator = new ValidationDecorator<SampleCommand, SampleResult>(
            next,
            [firstValidator, secondValidator]);

        // Перед следующим валидатором проверяется актуальное состояние токена отмены.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new SampleCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(1, firstValidator.CallCount);
        Assert.Equal(0, secondValidator.CallCount);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Создаёт успешный внешний результат с заданным успешным бизнес-вариантом тестовой команды.
    /// </summary>
    /// <param name="value">Значение успешного бизнес-варианта.</param>
    /// <returns>Внешний результат, содержащий бизнес-union с вариантом Accepted.</returns>
    private static Result<SampleResult, PipelineError> AcceptedOuter(string value)
    {
        // Сначала получаем бизнес-union, затем штатным неявным преобразованием помещаем его в успешный внешний вариант.
        SampleResult businessResult = new SampleResult.Accepted(value);

        return businessResult;
    }
}
