using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Pipeline;

/// <summary>
/// Проверяет декоратор авторизации: анонимный доступ, требования входа, разрешения, отмену и сохранение результата следующего этапа.
/// </summary>
public sealed class AuthorizationDecoratorTests
{
    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующий следующий этап независимо от политики.
    /// </summary>
    [Fact]
    public void Constructor_NullNext_ThrowsArgumentNullException()
    {
        // Берём анонимную политику, для которой отсутствие checker допустимо, чтобы проверить именно аргумент next.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<SampleCommand>();

        // Отсутствие следующего этапа — ошибка контракта вызова.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => new AuthorizationDecorator<SampleCommand, SampleResult>(
                null!,
                null,
                policy));

        Assert.Equal("next", exception.ParamName);
    }

    /// <summary>
    /// Проверяет, что конструктор отклоняет отсутствующую политику до вызова следующего этапа.
    /// </summary>
    [Fact]
    public void Constructor_NullPolicy_ThrowsArgumentNullException()
    {
        // Создаём следующий этап, который фиксирует ошибочный вызов, и передаём null вместо политики.
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));

        // Отсутствие политики — ошибка контракта вызова, а не анонимный доступ по умолчанию.
        ArgumentNullException exception = Assert.Throws<ArgumentNullException>(
            () => new AuthorizationDecorator<SampleCommand, SampleResult>(
                next,
                null,
                null!));

        Assert.Equal("policy", exception.ParamName);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что защищённая политика только с требованием входа не допускает отсутствующий checker.
    /// </summary>
    [Fact]
    public void Constructor_ProtectedAuthenticationPolicyWithNullChecker_ThrowsInvalidOperationException()
    {
        // Политика [RequireAuthentication] требует проверки личности, поэтому null checker — ошибка конфигурации.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<AuthenticatedCommand>();
        var next = new RecordingPipeline<AuthenticatedCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));

        // Ошибка обнаруживается в конструкторе до любого выполнения операции.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => new AuthorizationDecorator<AuthenticatedCommand, SampleResult>(
                next,
                null,
                policy));

        Assert.Contains(nameof(AuthenticatedCommand), exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IPermissionChecker), exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что защищённая политика разрешений не допускает отсутствующий checker.
    /// </summary>
    [Fact]
    public void Constructor_ProtectedPermissionPolicyWithNullChecker_ThrowsInvalidOperationException()
    {
        // Политика [RequirePermission] также неанонимна и не может выполняться без checker-а.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));

        // Сообщение называет тип операции и недостающую зависимость IPermissionChecker.
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
                next,
                null,
                policy));

        Assert.Contains(nameof(ReadDocumentsCommand), exception.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IPermissionChecker), exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что анонимная политика с null checker вызывает следующий этап ровно один раз с исходными аргументами.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AnonymousPolicyWithNullChecker_CallsNextOnceWithSameRequestAndToken()
    {
        // Анонимная операция не должна зависеть от IPermissionChecker.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<SampleCommand>();
        SampleResult businessResult = new SampleResult.Accepted("анонимно");
        var request = new SampleCommand("значение");
        using var cancellation = new CancellationTokenSource();
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult<Result<SampleResult, PipelineError>>(businessResult));
        var decorator = new AuthorizationDecorator<SampleCommand, SampleResult>(
            next,
            null,
            policy);

        // Декоратор пропускает запрос к следующему этапу и возвращает его результат без изменений.
        Result<SampleResult, PipelineError> result = await decorator.ExecuteAsync(
            request,
            cancellation.Token);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal(businessResult, accepted);
        Assert.Equal("анонимно", accepted.Value);
        Assert.Equal(1, next.CallCount);
        Assert.Same(request, next.LastRequest);
        Assert.Equal(cancellation.Token, next.LastToken);
    }

    /// <summary>
    /// Проверяет, что анонимная политика не обращается к переданному checker-у даже при его неаутентифицированном состоянии.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AnonymousPolicyWithUnauthenticatedChecker_IgnoresCheckerAndCallsNext()
    {
        // Даже неаутентифицированный checker не должен влиять на явно анонимную политику.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<SampleCommand>();
        var checker = new FakePermissionChecker(false);
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("анонимно")));
        var decorator = new AuthorizationDecorator<SampleCommand, SampleResult>(
            next,
            checker,
            policy);

        // Checker не вызывается, а следующий этап выполняется.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new SampleCommand("значение"),
                CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("анонимно", accepted.Value);
        Assert.Empty(checker.Calls);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что требование входа без подтверждённой личности даёт Unauthenticated и не вызывает следующий этап.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RequireAuthenticationAndUnauthenticated_ReturnsUnauthenticatedWithoutCallingNext()
    {
        // Проверяем политику [RequireAuthentication] с неаутентифицированным checker-ом.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<AuthenticatedCommand>();
        var checker = new FakePermissionChecker(false);
        var next = new RecordingPipeline<AuthenticatedCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<AuthenticatedCommand, SampleResult>(
            next,
            checker,
            policy);

        // Отказ представлен вариантом Unauthenticated внутри PipelineError, следующий этап не вызван.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new AuthenticatedCommand("значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        Unauthenticated unauthenticated = Assert.IsType<Unauthenticated>(error.Value);

        Assert.NotNull(unauthenticated);
        Assert.Equal(
            ["IsAuthenticated"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что аутентифицированный пользователь проходит политику только с требованием входа без проверки разрешений.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RequireAuthenticationAndAuthenticated_CallsNextOnceWithoutPermissionChecks()
    {
        // Политика [RequireAuthentication] не содержит разрешений, поэтому HasPermission не вызывается.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<AuthenticatedCommand>();
        var checker = new FakePermissionChecker(true);
        var next = new RecordingPipeline<AuthenticatedCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("доступно")));
        var decorator = new AuthorizationDecorator<AuthenticatedCommand, SampleResult>(
            next,
            checker,
            policy);

        // После успешной проверки личности следующий этап вызывается ровно один раз.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new AuthenticatedCommand("значение"),
                CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("доступно", accepted.Value);
        Assert.Equal(
            ["IsAuthenticated"],
            checker.Calls);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что политика разрешения при неаутентифицированном пользователе даёт Unauthenticated до проверки разрешений.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RequirePermissionAndUnauthenticated_ReturnsUnauthenticatedWithoutPermissionCheckOrNext()
    {
        // Даже назначенное разрешение не помогает неаутентифицированному пользователю: сначала проверяется личность.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var checker = new FakePermissionChecker(
            false,
            "Documents.Read");
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // HasPermission не вызывается, следующий этап не выполняется.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        Unauthenticated unauthenticated = Assert.IsType<Unauthenticated>(error.Value);

        Assert.NotNull(unauthenticated);
        Assert.Equal(
            ["IsAuthenticated"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отсутствие требуемого разрешения даёт Forbidden и не вызывает следующий этап.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RequirePermissionAndMissingPermission_ReturnsForbiddenWithoutCallingNext()
    {
        // Пользователь аутентифицирован, но требуемое разрешение не назначено.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var checker = new FakePermissionChecker(true);
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Проверяется точное имя разрешения; отказ представлен вариантом Forbidden.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        Forbidden forbidden = Assert.IsType<Forbidden>(error.Value);

        Assert.NotNull(forbidden);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что при наличии требуемого разрешения следующий этап вызывается ровно один раз с исходными запросом и токеном.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RequirePermissionAndGrantedPermission_CallsNextOnceWithSameRequestAndToken()
    {
        // Назначаем ровно требуемое разрешение и передаём отдельный токен отмены.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        SampleResult businessResult = new SampleResult.Accepted("прочитано");
        var request = new ReadDocumentsCommand("значение");
        using var cancellation = new CancellationTokenSource();
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult<Result<SampleResult, PipelineError>>(businessResult));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // После успешной проверки разрешения следующий этап получает тот же запрос и токен.
        Result<SampleResult, PipelineError> result = await decorator.ExecuteAsync(
            request,
            cancellation.Token);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal(businessResult, accepted);
        Assert.Equal("прочитано", accepted.Value);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(1, next.CallCount);
        Assert.Same(request, next.LastRequest);
        Assert.Equal(cancellation.Token, next.LastToken);
    }

    /// <summary>
    /// Проверяет, что при нескольких разрешениях отсутствие второго даёт Forbidden после проверки обоих.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MultiplePermissionsAndOneMissing_ReturnsForbiddenWithoutCallingNext()
    {
        // Назначено только первое разрешение: второе обязательно и должно привести к отказу.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ExportDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        var next = new RecordingPipeline<ExportDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ExportDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Оба разрешения проверены в порядке объявления, отказ — Forbidden, следующий этап не вызван.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new ExportDocumentsCommand("значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        Forbidden forbidden = Assert.IsType<Forbidden>(error.Value);

        Assert.NotNull(forbidden);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read", "HasPermission:Documents.Export"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что при отсутствии первого разрешения декоратор сразу возвращает Forbidden и не проверяет остальные.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MultiplePermissionsAndFirstMissing_StopsAtFirstMissingPermissionWithoutCallingNext()
    {
        // Назначено только второе разрешение: первое отсутствует, поэтому проверка прекращается на нём.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ExportDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Export");
        var next = new RecordingPipeline<ExportDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ExportDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Первое отсутствующее разрешение даёт Forbidden; HasPermission вызывается только для него.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new ExportDocumentsCommand("значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        Forbidden forbidden = Assert.IsType<Forbidden>(error.Value);

        Assert.NotNull(forbidden);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что при наличии всех разрешений следующий этап вызывается один раз с исходным запросом.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_MultiplePermissionsAllGranted_CallsNextOnce()
    {
        // Назначаем оба разрешения, чтобы политика с логическим И прошла полностью.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ExportDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read",
            "Documents.Export");
        var request = new ExportDocumentsCommand("значение");
        var next = new RecordingPipeline<ExportDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(AcceptedOuter("экспортировано")));
        var decorator = new AuthorizationDecorator<ExportDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Проверяются личность и оба разрешения по порядку, затем выполняется следующий этап.
        Result<SampleResult, PipelineError> result = await decorator.ExecuteAsync(
            request,
            CancellationToken.None);
        SampleResult business = Assert.IsType<SampleResult>(result.Value);
        SampleResult.Accepted accepted = Assert.IsType<SampleResult.Accepted>(business.Value);

        Assert.Equal("экспортировано", accepted.Value);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read", "HasPermission:Documents.Export"],
            checker.Calls);
        Assert.Equal(1, next.CallCount);
        Assert.Same(request, next.LastRequest);
    }

    /// <summary>
    /// Проверяет, что декоратор работает с защищённым запросом и строковым бизнес-результатом.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ProtectedQueryWithGrantedPermission_ReturnsNextBusinessResult()
    {
        // Политика разрешения для запроса строится по атрибуту [RequirePermission] конкретного типа ProtectedQuery.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ProtectedQuery>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        var next = new RecordingPipeline<ProtectedQuery, Result<string, PipelineError>>(
            (_, _) => Task.FromResult<Result<string, PipelineError>>("защищённый ответ"));
        var decorator = new AuthorizationDecorator<ProtectedQuery, string>(
            next,
            checker,
            policy);

        // Успешная авторизация возвращает строковый бизнес-результат следующего этапа без обёртки.
        Result<string, PipelineError> result =
            await decorator.ExecuteAsync(
                new ProtectedQuery("значение"),
                CancellationToken.None);

        Assert.Equal("защищённый ответ", Assert.IsType<string>(result.Value));
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что ошибка валидации следующего этапа возвращается как тот же PipelineError с ValidationFailed.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AuthorizedAndNextReturnsValidationFailed_ReturnsSamePipelineErrorUnchanged()
    {
        // Следующий этап возвращает внешний отказ валидации; авторизация уже пройдена.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        var validationFailed = new ValidationFailed([new FieldError(
            "value",
            "Укажите значение.")]);
        PipelineError expectedError = validationFailed;
        Result<SampleResult, PipelineError> expected = expectedError;
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromResult(expected));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Декоратор не подменяет ValidationFailed и возвращает объект ошибки без изменений.
        Result<SampleResult, PipelineError> result =
            await decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                CancellationToken.None);
        PipelineError error = Assert.IsType<PipelineError>(result.Value);
        ValidationFailed stored = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Same(validationFailed, stored);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение следующего этапа после успешной авторизации пробрасывается без подмены.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_AuthorizedAndNextThrows_PropagatesSameException()
    {
        // Checker пропускает запрос, а следующий этап выбрасывает техническое исключение.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        var exception = new InvalidOperationException("Сбой следующего этапа.");
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => Task.FromException<Result<SampleResult, PipelineError>>(exception));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Исключение не превращается в PipelineError и выходит тем же объектом.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(1, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение свойства IsAuthenticated у checker-а пробрасывается без подмены отказом.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_IsAuthenticatedThrows_PropagatesSameExceptionWithoutCheckingPermissionsOrNext()
    {
        // Имитируем технический сбой проверки личности.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var exception = new InvalidOperationException("Сбой проверки личности.");
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read") { IsAuthenticatedException = exception };
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Сбой checker-а не маскируется вариантом Unauthenticated.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(
            ["IsAuthenticated"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что исключение HasPermission у checker-а пробрасывается без подмены отказом Forbidden.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_HasPermissionThrows_PropagatesSameExceptionWithoutCallingNext()
    {
        // Имитируем технический сбой проверки разрешения.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var exception = new InvalidOperationException("Сбой проверки разрешения.");
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read") { HasPermissionException = exception };
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Сбой checker-а не маскируется вариантом Forbidden.
        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                CancellationToken.None));

        Assert.Same(exception, thrown);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что предотменённый токен защищённой политики останавливает выполнение до checker-а и следующего этапа.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_PreCanceledTokenWithProtectedPolicy_ThrowsWithoutCallingCheckerOrNext()
    {
        // Создаём уже отменённый токен и исправные зависимости, чтобы проверить порядок раннего выхода.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read");
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Отмена имеет приоритет и не даёт обратиться к checker-у или следующему этапу.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Empty(checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что предотменённый токен анонимной политики останавливает выполнение до следующего этапа.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_PreCanceledTokenWithAnonymousPolicy_ThrowsWithoutCallingNext()
    {
        // Анонимная политика не отменяет общий контракт отмены до следующего этапа.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<SampleCommand>();
        var next = new RecordingPipeline<SampleCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<SampleCommand, SampleResult>(
            next,
            null,
            policy);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Наблюдается штатное OperationCanceledException с исходным токеном.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new SampleCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена токена внутри IsAuthenticated не превращается в успех или отказ и не доходит до следующего этапа.
    /// </summary>
    /// <param name="isAuthenticated">Значение, которое checker возвращает после отмены токена.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_CancellationInsideIsAuthenticated_ThrowsBeforePermissionChecksAndNext(bool isAuthenticated)
    {
        // Checker отменяет токен во время чтения IsAuthenticated, возвращая как false, так и true.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        using var cancellation = new CancellationTokenSource();
        var checker = new FakePermissionChecker(
            isAuthenticated,
            "Documents.Read")
        {
            OnIsAuthenticated = () => cancellation.Cancel()
        };
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Отмена имеет приоритет над решением checker-а; разрешения уже не проверяются.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(
            ["IsAuthenticated"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена внутри HasPermission при отказе в разрешении даёт отмену, а не Forbidden.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_CancellationInsideDeniedPermission_ThrowsInsteadOfForbiddenWithoutCallingNext()
    {
        // Checker отменяет токен и возвращает false, что без повторной проверки токена дало бы Forbidden.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ReadDocumentsCommand>();
        using var cancellation = new CancellationTokenSource();
        var checker = new FakePermissionChecker(true)
        {
            OnHasPermission = _ => cancellation.Cancel()
        };
        var next = new RecordingPipeline<ReadDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ReadDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // Наблюдается отмена, а не Forbidden; следующий этап не вызван.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new ReadDocumentsCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
        Assert.Equal(0, next.CallCount);
    }

    /// <summary>
    /// Проверяет, что отмена внутри успешной проверки первого разрешения не запускает оставшиеся проверки и следующий этап.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_CancellationInsideGrantedPermission_StopsBeforeRemainingPermissionsAndNext()
    {
        // Checker отменяет токен на первом разрешении и возвращает true, что без проверки отмены привело бы к успеху.
        AuthorizationPolicy policy = AuthorizationPolicyResolver.Resolve<ExportDocumentsCommand>();
        using var cancellation = new CancellationTokenSource();
        var checker = new FakePermissionChecker(
            true,
            "Documents.Read",
            "Documents.Export")
        {
            OnHasPermission = permission =>
            {
                if (permission == "Documents.Read")
                {
                    cancellation.Cancel();
                }
            }
        };
        var next = new RecordingPipeline<ExportDocumentsCommand, Result<SampleResult, PipelineError>>(
            (_, _) => throw new Xunit.Sdk.XunitException("Следующий этап не должен вызываться."));
        var decorator = new AuthorizationDecorator<ExportDocumentsCommand, SampleResult>(
            next,
            checker,
            policy);

        // После отмены второе разрешение не проверяется, следующий этап не вызывается.
        OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ExecuteAsync(
                new ExportDocumentsCommand("значение"),
                cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal(
            ["IsAuthenticated", "HasPermission:Documents.Read"],
            checker.Calls);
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
