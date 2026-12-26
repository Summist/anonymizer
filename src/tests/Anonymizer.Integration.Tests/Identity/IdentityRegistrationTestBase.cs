using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Изолирует базу каждого сценария регистрации и запускает команды через конвейеры модуля.
/// </summary>
public abstract class IdentityRegistrationTestBase : IClassFixture<PostgresDatabaseFixture>, IAsyncLifetime
{
    /// <summary>Тестовый адрес со смешанным регистром для проверки нормализации.</summary>
    protected const string Email = "Member@Example.Test";

    /// <summary>Тестовая строка с двумя значимыми пробелами по краям.</summary>
    protected const string Password = "  registration test  ";

    /// <summary>Имя в синтетическом профиле.</summary>
    protected const string FirstName = "Анна";

    /// <summary>Фамилия в синтетическом профиле.</summary>
    protected const string LastName = "Тестова";

    /// <summary>Максимальная длительность операции с базой.</summary>
    protected static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(45);

    private readonly PostgresDatabaseFixture _fixture;
    private readonly string _databaseName = $"identity_registration_{Guid.NewGuid():N}";
    private readonly ServiceProvider _provider;

    /// <summary>
    /// Создаёт отдельный контейнер зависимостей со строкой подключения к базе текущего теста.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    protected IdentityRegistrationTestBase(PostgresDatabaseFixture fixture)
    {
        // Изолируем записи тестов и подменяем только источник личности вызывающего пользователя.
        ArgumentNullException.ThrowIfNull(fixture);
        _fixture = fixture;
        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = _databaseName };
        var services = new ServiceCollection();
        ConnectionString = connection.ConnectionString;
        services.AddIdentityModule(ConnectionString);
        services.AddScoped<Caller>();
        services.AddScoped<ICurrentUser>(provider => provider.GetRequiredService<Caller>());
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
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
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_databaseName}\"", connection);
        await create.ExecuteNonQueryAsync(limit.Token);

        // Применяем миграции так же, как при первичной настройке.
        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await context.Database.MigrateAsync(limit.Token);
    }

    /// <summary>
    /// Освобождает зависимости теста. Все базы удаляются вместе с контейнером класса.
    /// </summary>
    /// <returns>Задача освобождения ресурсов.</returns>
    public async Task DisposeAsync()
    {
        // Освобождаем созданные модулем асинхронные зависимости до остановки PostgreSQL.
        await _provider.DisposeAsync();
    }

    /// <summary>
    /// Возвращает строку подключения к изолированной базе для наблюдения за параллельной транзакцией.
    /// </summary>
    protected string ConnectionString { get; }

    /// <summary>
    /// Создаёт отдельную область зависимостей с заданным вызывающим пользователем.
    /// </summary>
    /// <param name="callerId">Идентификатор текущего пользователя или отсутствие аутентификации.</param>
    /// <returns>Область с независимым контекстом базы.</returns>
    protected AsyncServiceScope CreateScope(Guid? callerId = null)
    {
        // Меняем только источник идентификаторов. Активность и права проверяет сам модуль.
        AsyncServiceScope scope = _provider.CreateAsyncScope();
        Caller caller = scope.ServiceProvider.GetRequiredService<Caller>();
        caller.UserId = callerId;
        caller.SessionId = callerId.HasValue ? Guid.NewGuid() : null;
        return scope;
    }

    /// <summary>
    /// Создаёт первого администратора штатным конвейером первичной настройки.
    /// </summary>
    /// <returns>Профиль первого администратора.</returns>
    protected async Task<UserDto> SetupAsync()
    {
        // Начальное состояние создаём через действующий сценарий, включая назначение роли Admin.
        var command = new SetupCommand("owner@example.test", "owner", "owner-test-password", "Иван", "Тестов");
        SetupResult result = await ExecuteAsync<SetupCommand, SetupResult>(command);
        return Assert.IsType<UserDto>(result.Value);
    }

    /// <summary>
    /// Создаёт отдельную область зависимостей и выполняет команду с корректными входными данными.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата обработчика.</typeparam>
    /// <param name="command">Проверяемая команда.</param>
    /// <param name="callerId">Идентификатор вызывающего пользователя или отсутствие аутентификации.</param>
    /// <param name="start">Необязательный общий сигнал для параллельных попыток.</param>
    /// <returns>Внутренний результат успешно проверенной команды.</returns>
    protected async Task<TResult> ExecuteAsync<TCommand, TResult>(
        TCommand command,
        Guid? callerId = null,
        Task? start = null)
        where TCommand : ICommand<TResult>
    {
        // Изоляция областей исключает совместное использование контекста базы в гонке.
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope(callerId);
        IPipeline<TCommand, Result<TResult, ValidationFailed>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<TCommand, Result<TResult, ValidationFailed>>>();

        // Ограничиваем и ожидание старта, и выполнение операции одним сроком.
        if (start is not null)
        {
            await start.WaitAsync(limit.Token);
        }

        Result<TResult, ValidationFailed> result = await pipeline.ExecuteAsync(command, limit.Token);
        return Assert.IsType<TResult>(result.Value);
    }

    /// <summary>
    /// Преобразует результат самостоятельной регистрации в созданный профиль или признак конфликта.
    /// </summary>
    /// <param name="result">Результат команды Register.</param>
    /// <returns>Созданный профиль либо <see langword="null"/> для <see cref="RegistrationConflict"/>.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">Получен исход, недопустимый в сценарии конкурентного дубля.</exception>
    protected static UserDto? ToCreatedOrConflict(RegisterResult result)
    {
        // В гонке допустимы только успешное создание и конфликт; остальные варианты означают дефект сценария.
        return result switch
        {
            UserDto user => user,
            RegistrationConflict => null,
            RegisterResult.SetupRequired => throw new Xunit.Sdk.XunitException("Настройка уже выполнена."),
            RegistrationRoleUnavailable => throw new Xunit.Sdk.XunitException("Роль пользователя должна существовать.")
        };
    }

    /// <summary>
    /// Преобразует результат административного создания в созданный профиль или признак конфликта.
    /// </summary>
    /// <param name="result">Результат команды CreateUser.</param>
    /// <returns>Созданный профиль либо <see langword="null"/> для <see cref="RegistrationConflict"/>.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">Получен исход, недопустимый в сценарии конкурентного дубля.</exception>
    protected static UserDto? ToCreatedOrConflict(CreateUserResult result)
    {
        // В гонке допустимы только успешное создание и конфликт; остальные варианты означают дефект сценария.
        return result switch
        {
            UserDto user => user,
            RegistrationConflict => null,
            CreateUserResult.Unauthenticated => throw new Xunit.Sdk.XunitException(
                "Вызывающий администратор должен быть аутентифицирован."),
            CreateUserResult.Forbidden => throw new Xunit.Sdk.XunitException(
                "Вызывающий должен быть активным администратором."),
            RegistrationRoleUnavailable => throw new Xunit.Sdk.XunitException("Роль пользователя должна существовать.")
        };
    }

    /// <summary>
    /// Проверяет, что ровно одна из двух команд создала пользователя, а вторая получила конфликт.
    /// </summary>
    /// <param name="outcomes">Два исхода, где отсутствие профиля обозначает конфликт.</param>
    /// <param name="username">Имя из первой команды.</param>
    /// <param name="secondEmail">Адрес из второй команды.</param>
    /// <param name="secondUsername">Имя из второй команды.</param>
    /// <returns>Задача проверки победителя и состояния базы.</returns>
    protected async Task AssertSingleWinnerAsync(
        UserDto?[] outcomes, string username, string secondEmail, string secondUsername)
    {
        // Победить может любая команда, но сохранённые поля обязаны принадлежать одной из них целиком.
        UserDto created = Assert.Single(outcomes.OfType<UserDto>());
        Assert.Single(outcomes, item => item is null);
        Assert.Equal(UserRole.User, created.Role);
        Assert.True((created.Email == Email && created.Username == username)
            || (created.Email == secondEmail.Trim() && created.Username == secondUsername.Trim()));

        await AssertCreatedAsync(created, UserRole.User, created.Email, created.Username);
        await AssertStateAsync(2, 2);
    }

    /// <summary>
    /// Сверяет возвращённый профиль с данными, повторно прочитанными из базы, не выбирая победителя гонки.
    /// </summary>
    /// <param name="created">Профиль из результата команды.</param>
    /// <param name="expectedRole">Ожидаемая роль созданного пользователя.</param>
    /// <param name="email">Ожидаемый адрес.</param>
    /// <param name="username">Ожидаемое имя пользователя.</param>
    /// <returns>Задача проверки профиля, пароля и назначенной роли.</returns>
    protected async Task AssertCreatedAsync(UserDto created, UserRole expectedRole, string email, string username)
    {
        // Новый контекст проверяет зафиксированное состояние независимо от исходной транзакции.
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User user = await context.Users.AsNoTracking().SingleAsync(item => item.Id == created.Id, limit.Token);
        Assert.NotEqual(Guid.Empty, user.Id);
        Assert.True(user.IsActive);
        Assert.True(user.CanSignIn());

        // Возвращённый DTO должен совпадать с сохранёнными полями, а нормализованные ключи — с верхним регистром.
        Assert.Equal(email, user.Email);
        Assert.Equal(username, user.UserName);
        Assert.Equal(email.ToUpperInvariant(), user.NormalizedEmail);
        Assert.Equal(username.ToUpperInvariant(), user.NormalizedUserName);
        Assert.Equal(FirstName, user.FirstName);
        Assert.Equal(LastName, user.LastName);
        Assert.Null(user.Patronymic);

        // Должен работать именно заданный пароль, включая пробелы по краям.
        UserManager<User> manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        Assert.False(string.IsNullOrWhiteSpace(user.PasswordHash));
        Assert.NotEqual(Password, user.PasswordHash);
        Assert.True(await manager.CheckPasswordAsync(user, Password));

        // Читаем фактические роли и проверяем совместимость с построением профиля при входе.
        IList<string> roles = await manager.GetRolesAsync(user);
        Result<UserDto, UserProfileViolation> mapped = UserProfileMapper.Map(user, roles.ToArray());
        var expected = new UserDto(
            user.Id,
            email,
            username,
            expectedRole,
            FirstName,
            LastName,
            null);
        Assert.Equal(expected, Assert.IsType<UserDto>(mapped.Value));
        Assert.Equal(expected, created);
    }

    /// <summary>
    /// Проверяет число пользователей, назначенных ролей и отсутствие автоматического входа.
    /// </summary>
    /// <param name="expectedUsers">Ожидаемое число пользователей.</param>
    /// <param name="expectedUserRoles">Ожидаемое число назначений ролей.</param>
    /// <returns>Задача проверки сохранённых данных.</returns>
    protected async Task AssertStateAsync(int expectedUsers, int expectedUserRoles)
    {
        // Каждый сценарий читает только зафиксированное состояние в отдельном контексте.
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.Equal(expectedUsers, await context.Users.CountAsync(limit.Token));
        Assert.Equal(expectedUserRoles, await context.UserRoles.CountAsync(limit.Token));
        Assert.False(await context.Sessions.AnyAsync(limit.Token));
    }

    /// <summary>
    /// Хранит только идентификаторы текущего запроса. Роль и активность берутся из базы.
    /// </summary>
    private sealed class Caller : ICurrentUser
    {
        /// <summary>
        /// Возвращает или задаёт идентификатор вызывающего пользователя.
        /// </summary>
        public Guid? UserId { get; set; }

        /// <summary>
        /// Возвращает или задаёт идентификатор текущей сессии.
        /// </summary>
        public Guid? SessionId { get; set; }
    }
}
