using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Features.CreateUser;
using Anonymizer.Identity.Application.Features.Register;
using Anonymizer.Identity.Application.Users.Creation;
using Anonymizer.Identity.Application.Users.Profiles;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.Persistence;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests.Identity;

/// <summary>
/// Изолирует базу каждого сценария регистрации и запускает команды через конвейеры модуля.
/// </summary>
public abstract class IdentityRegistrationTestBase : IdentityDatabaseTestBase
{
    /// <summary>Тестовый адрес со смешанным регистром для проверки нормализации.</summary>
    protected const string Email = "Member@Example.Test";

    /// <summary>Тестовая строка с двумя значимыми пробелами по краям.</summary>
    protected const string Password = "  registration test  ";

    /// <summary>Имя в синтетическом профиле.</summary>
    protected const string FirstName = "Анна";

    /// <summary>Фамилия в синтетическом профиле.</summary>
    protected const string LastName = "Тестова";

    /// <summary>
    /// Подменяет только источник идентификаторов для проверки регистрации.
    /// </summary>
    /// <param name="fixture">Общий для класса экземпляр PostgreSQL.</param>
    protected IdentityRegistrationTestBase(PostgresDatabaseFixture fixture)
        : base(
            fixture,
            services =>
        {
            services.AddScoped<Caller>();
            services.AddScoped<ICurrentUser>(provider => provider.GetRequiredService<Caller>());
        })
    {
        // Роли и активность вызывающего по-прежнему проверяются через реальную базу.
    }

    /// <summary>
    /// Создаёт отдельную область зависимостей с явно заданным снимком вызывающего пользователя.
    /// </summary>
    /// <param name="caller">
    /// Явные сведения о вызывающем; без значения моделируется анонимный запрос без роли и сессии.
    /// </param>
    /// <returns>Область с независимым контекстом базы.</returns>
    protected AsyncServiceScope CreateScope(CallerAccount? caller = null)
    {
        // Переносим в тестовый двойник только явно заданные идентичность и роль вызывающего.
        AsyncServiceScope scope = Services.CreateAsyncScope();
        Caller currentCaller = scope.ServiceProvider.GetRequiredService<Caller>();
        currentCaller.UserId = caller?.UserId;
        currentCaller.SessionId = caller?.SessionId;
        currentCaller.Role = caller?.Role;
        currentCaller.IsAuthenticated = caller?.IsAuthenticated ?? false;

        return scope;
    }

    /// <summary>
    /// Выполняет команду в независимой области с заданным вызывающим.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип результата.</typeparam>
    /// <param name="command">Проверяемая команда.</param>
    /// <param name="caller">Явный снимок вызывающего; без значения запрос анонимный.</param>
    /// <param name="start">Общий сигнал старта параллельных операций.</param>
    /// <returns>Результат обработчика.</returns>
    protected async Task<TResult> ExecuteAsync<TCommand, TResult>(
        TCommand command,
        CallerAccount? caller = null,
        Task? start = null)
        where TCommand : ICommand<TResult>
    {
        // Для успешных и бизнес-отказных сценариев проверяем только бизнес-вариант внешнего Result.
        Result<TResult, PipelineError> result = await ExecuteResultAsync<TCommand, TResult>(
            command,
            caller,
            start);

        return Assert.IsType<TResult>(result.Value);
    }

    /// <summary>
    /// Выполняет команду в независимой области и возвращает внешний <see cref="Result{TValue, TError}"/> конвейера.
    /// </summary>
    /// <typeparam name="TCommand">Тип команды.</typeparam>
    /// <typeparam name="TResult">Тип бизнес-результата.</typeparam>
    /// <param name="command">Проверяемая команда.</param>
    /// <param name="caller">Явный снимок вызывающего; без значения запрос анонимный.</param>
    /// <param name="start">Общий сигнал старта параллельных операций.</param>
    /// <returns>Внешний результат с бизнес-исходом либо <see cref="PipelineError"/>.</returns>
    protected async Task<Result<TResult, PipelineError>> ExecuteResultAsync<TCommand, TResult>(
        TCommand command,
        CallerAccount? caller = null,
        Task? start = null)
        where TCommand : ICommand<TResult>
    {
        // Изоляция областей исключает совместное использование контекста базы в гонке.
        await using AsyncServiceScope scope = CreateScope(caller);

        if (start is not null)
        {
            await start.WaitAsync(TestToken);
        }

        // Возвращаем весь внешний результат, чтобы тесты различали отказ декоратора и бизнес-отказ.
        IPipeline<TCommand, Result<TResult, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<TCommand, Result<TResult, PipelineError>>>();

        return await pipeline.ExecuteAsync(
            command,
            TestToken);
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
        UserDto?[] outcomes,
        string username,
        string secondEmail,
        string secondUsername)
    {
        // Победить может любая команда, но сохранённые поля обязаны принадлежать одной из них целиком.
        UserDto created = Assert.Single(outcomes.OfType<UserDto>());

        Assert.Single(outcomes, item => item is null);
        Assert.Equal(UserRole.User, created.Role);
        Assert.True((created.Email == Email && created.Username == username)
            || (created.Email == secondEmail.Trim() && created.Username == secondUsername.Trim()));

        await AssertCreatedAsync(
            created,
            UserRole.User,
            created.Email,
            created.Username);
        await AssertStateAsync(
            2,
            2);
    }

    /// <summary>
    /// Сверяет возвращённый профиль с данными, повторно прочитанными из базы, не выбирая победителя гонки.
    /// </summary>
    /// <param name="created">Профиль из результата команды.</param>
    /// <param name="expectedRole">Ожидаемая роль созданного пользователя.</param>
    /// <param name="email">Ожидаемый адрес.</param>
    /// <param name="username">Ожидаемое имя пользователя.</param>
    /// <returns>Задача проверки профиля, пароля и назначенной роли.</returns>
    protected async Task AssertCreatedAsync(
        UserDto created,
        UserRole expectedRole,
        string email,
        string username)
    {
        // Новый контекст проверяет зафиксированное состояние независимо от исходной транзакции.
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        User user = await dbContext.Users.AsNoTracking().SingleAsync(
            item => item.Id == created.Id,
            limit.Token);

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
        Assert.True(await manager.CheckPasswordAsync(
            user,
            Password));

        // Читаем фактические роли и проверяем совместимость с построением профиля при входе.
        IList<string> roles = await manager.GetRolesAsync(user);
        Result<UserDto, UserProfileViolation> mapped = UserProfileMapper.Map(
            user,
            roles.ToArray());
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
    protected async Task AssertStateAsync(
        int expectedUsers,
        int expectedUserRoles)
    {
        // Каждый сценарий читает только зафиксированное состояние в отдельном контексте.
        using var limit = new CancellationTokenSource(OperationTimeout);
        await using AsyncServiceScope scope = CreateScope();
        IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Equal(expectedUsers, await dbContext.Users.CountAsync(limit.Token));
        Assert.Equal(expectedUserRoles, await dbContext.UserRoles.CountAsync(limit.Token));
        Assert.False(await dbContext.Sessions.AnyAsync(limit.Token));
    }

    /// <summary>
    /// Явно описывает снимок вызывающего пользователя, передаваемый в тестовый двойник <see cref="ICurrentUser"/>.
    /// </summary>
    /// <param name="UserId">Идентификатор аутентифицированного пользователя или отсутствие значения.</param>
    /// <param name="SessionId">Идентификатор аутентифицированной сессии или отсутствие значения.</param>
    /// <param name="Role">Актуальная системная роль из доверенных claims или отсутствие значения.</param>
    /// <param name="IsAuthenticated">Признак полной аутентифицированной личности приложения.</param>
    /// <remarks>
    /// Двойник не назначает роль по умолчанию: каждый сценарий сам выбирает анонимный,
    /// пользовательский или административный снимок. Фактическая активность и состав ролей в БД
    /// по-прежнему проверяются инфраструктурой модуля.
    /// </remarks>
    protected sealed record CallerAccount(
        Guid? UserId,
        Guid? SessionId,
        UserRole? Role,
        bool IsAuthenticated)
    {
        /// <summary>
        /// Возвращает анонимный снимок без идентификаторов, сессии и роли.
        /// </summary>
        public static CallerAccount Anonymous { get; } = new(
            null,
            null,
            null,
            false);

        /// <summary>
        /// Создаёт полный аутентифицированный снимок с заданными пользователем и ролью.
        /// </summary>
        /// <param name="userId">Идентификатор пользователя из проверенных claims.</param>
        /// <param name="role">Системная роль из проверенных claims.</param>
        /// <returns>Снимок с непустой сессией и признаком аутентификации.</returns>
        public static CallerAccount Authenticated(
            Guid userId,
            UserRole role)
        {
            // Сессия обязательна для полного контекста, даже если права проверяются по роли из claims.
            return new CallerAccount(
                userId,
                Guid.NewGuid(),
                role,
                true);
        }
    }

    /// <summary>
    /// Хранит явно заданный снимок текущего запроса; активность и состав ролей в БД проверяются отдельно.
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

        /// <summary>
        /// Возвращает или задаёт системную роль из доверенной личности запроса.
        /// </summary>
        public UserRole? Role { get; set; }

        /// <summary>
        /// Возвращает или задаёт признак полного аутентифицированного контекста.
        /// </summary>
        public bool IsAuthenticated { get; set; }
    }
}
