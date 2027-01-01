using System.Security.Claims;
using System.Security.Cryptography;

using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.ChangePassword;
using Anonymizer.Identity.Application.Features.Login;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Infrastructure.Authentication;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;
using Anonymizer.Infrastructure.DependencyInjection;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Создаёт отдельную базу для каждого сценария и запускает команды через зарегистрированные конвейеры.
/// </summary>
public abstract class IdentityDatabaseTestBase : IClassFixture<PostgresDatabaseFixture>, IAsyncLifetime, IAsyncDisposable
{
    /// <summary>
    /// Адрес первого администратора в тестовой базе.
    /// </summary>
    protected const string OwnerEmail = "owner@example.test";

    /// <summary>
    /// Синтетический пароль первичной настройки.
    /// </summary>
    protected const string OwnerPassword = "owner-test-password";

    /// <summary>
    /// Отдельный секрет для первичной настройки изолированной базы теста.
    /// </summary>
    protected string SetupSecret { get; } = RandomNumberGenerator.GetHexString(64);

    /// <summary>
    /// Максимальная длительность операции с базой.
    /// </summary>
    protected static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(45);

    private readonly PostgresDatabaseFixture _fixture;
    private readonly string _databaseName = $"identity_test_{Guid.NewGuid():N}";
    private readonly CancellationTokenSource _limit = new(OperationTimeout);

    /// <summary>
    /// Зависимости проверяемого экземпляра модуля.
    /// </summary>
    protected ServiceProvider Services { get; }

    /// <summary>
    /// Общий предел времени выполнения сценария.
    /// </summary>
    protected CancellationToken TestToken => _limit.Token;

    /// <summary>
    /// Создаёт отдельный контейнер зависимостей со строкой подключения к базе текущего теста.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    /// <param name="configure">Дополнительная настройка зависимостей теста.</param>
    protected IdentityDatabaseTestBase(
        PostgresDatabaseFixture fixture,
        Action<IServiceCollection>? configure = null)
    {
        // База и зависимости принадлежат только текущему тесту.
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = _databaseName };
        var services = new ServiceCollection();
        ConnectionString = connection.ConnectionString;
        services.AddSingleton<IConfiguration>(_ => new ConfigurationManager { ["Identity:SetupSecret"] = SetupSecret });
        services.AddIdentityModule(ConnectionString);
        configure?.Invoke(services);
        services.AddIntegrationEvents();
        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>
    /// Создаёт пустую базу и применяет миграции модуля с начальными ролями.
    /// </summary>
    /// <returns>Задача подготовки схемы.</returns>
    public async Task InitializeAsync()
    {
        // Имя базы получено только из случайного идентификатора теста.
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using NpgsqlConnection connection = await _fixture.DataSource.OpenConnectionAsync(limit.Token);
        await using var create = new NpgsqlCommand(
            $"CREATE DATABASE \"{_databaseName}\"",
            connection);
        await create.ExecuteNonQueryAsync(limit.Token);

        // Применяем миграции так же, как при первичной настройке.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.MigrateAsync(limit.Token);
    }

    /// <summary>
    /// Освобождает зависимости теста. Все базы удаляются вместе с контейнером класса.
    /// </summary>
    /// <returns>Задача освобождения ресурсов.</returns>
    public async Task DisposeAsync()
    {
        // Освобождаем созданные модулем асинхронные зависимости до остановки PostgreSQL.
        await ((IAsyncDisposable)this).DisposeAsync();
    }

    /// <summary>
    /// Освобождает таймер и все зависимости сценария.
    /// </summary>
    /// <returns>Задача освобождения ресурсов.</returns>
    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        // Общий срок ограничивает все обращения к базе в рамках теста.
        _limit.Dispose();
        await Services.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Возвращает строку подключения к изолированной базе для наблюдения за параллельной транзакцией.
    /// </summary>
    protected string ConnectionString { get; }

    /// <summary>
    /// Создаёт первого администратора штатной командой модуля.
    /// </summary>
    /// <returns>Профиль администратора.</returns>
    protected async Task<UserDto> SetupAsync()
    {
        // Отдельная область исключает чтение данных из отслеживаемых сущностей.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        var command = new SetupCommand(
            OwnerEmail,
            "owner",
            OwnerPassword,
            "Иван",
            "Тестов",
            setupSecret: SetupSecret);
        SetupResult result = await SendAsync<SetupCommand, SetupResult>(
            scope.ServiceProvider,
            command);

        return Assert.IsType<UserDto>(result.Value);
    }

    /// <summary>
    /// Подготавливает подтверждённый адрес для тестов, не проверяющих доставку писем.
    /// </summary>
    protected async Task ConfirmMemberEmailAsync(Guid userId)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        int updated = await dbContext.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    user => user.EmailConfirmed,
                    true),
                TestToken);

        Assert.Equal(1, updated);
    }

    /// <summary>
    /// Выполняет вход с проверкой ожидаемого успешного результата.
    /// </summary>
    /// <param name="email">Адрес пользователя.</param>
    /// <param name="password">Тестовый пароль.</param>
    /// <returns>Созданная сессия и профиль.</returns>
    protected async Task<LoginResult.Authenticated> LoginAsync(
        string email = OwnerEmail,
        string password = OwnerPassword)
    {
        // Каждый вход должен создавать собственную сессию.
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        LoginResult result = await SendAsync<LoginCommand, LoginResult>(
            scope.ServiceProvider,
            new LoginCommand(
                email,
                password));

        return Assert.IsType<LoginResult.Authenticated>(result.Value);
    }

    /// <summary>
    /// Выполняет команду с корректным форматом полей в переданной области.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип внутреннего результата.</typeparam>
    /// <param name="services">Зависимости запроса.</param>
    /// <param name="command">Проверяемая команда.</param>
    /// <returns>Результат обработчика после успешной валидации полей.</returns>
    protected async Task<TResult> SendAsync<TCommand, TResult>(
        IServiceProvider services,
        TCommand command)
        where TCommand : ICommand<TResult>
    {
        // Снимаем общий внешний Result конвейера; успешный бизнес-исход проверяет сам тест.
        IPipeline<TCommand, Result<TResult, PipelineError>> pipeline =
            services.GetRequiredService<IPipeline<TCommand, Result<TResult, PipelineError>>>();
        Result<TResult, PipelineError> result = await pipeline.ExecuteAsync(
            command,
            TestToken);

        return Assert.IsType<TResult>(result.Value);
    }

    /// <summary>
    /// Публикует событие через штатный конвейер смены пароля.
    /// </summary>
    /// <returns>Задача смены пароля владельца.</returns>
    protected async Task ChangeOwnerPasswordAsync()
    {
        // Используем только проверенную сессию владельца.
        LoginResult.Authenticated login = await LoginAsync();
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        ISessionValidator validator = scope.ServiceProvider.GetRequiredService<ISessionValidator>();
        ValidatedSession session = Assert.IsType<ValidatedSession>((await validator.ValidateAsync(
            login.SessionToken,
            TestToken)).Value);
        var identity = new ClaimsIdentity("TestSession");
        identity.AddClaim(new Claim(
            IdentityClaimTypes.UserId,
            session.UserId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.SessionId,
            session.SessionId.ToString()));
        identity.AddClaim(new Claim(
            IdentityClaimTypes.Role,
            session.Role.ToString()));

        // Доставка события должна работать без контекста запроса.
        IHttpContextAccessor accessor = Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };

        try
        {
            var command = new ChangePasswordCommand(
                OwnerPassword,
                "replacement-test-password");
            Result<Unit, OperationError> result = await SendAsync<ChangePasswordCommand, Result<Unit, OperationError>>(
                scope.ServiceProvider,
                command);

            Assert.IsType<Unit>(result.Value);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
