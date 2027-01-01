using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Users;
using Anonymizer.Identity.Infrastructure.DependencyInjection;

using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.Passwords;

/// <summary>
/// Проверяет <c>PasswordVerifier</c>: использование внедрённого <see cref="IPasswordHasher{TUser}"/>,
/// фиктивную проверку для неизвестного пользователя и отсутствие неявного обновления хеша.
/// </summary>
public sealed class PasswordVerifierTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1";
    private static readonly DateTimeOffset _createdAt = new(
        2026,
        12,
        26,
        12,
        0,
        0,
        TimeSpan.Zero);
    private const string Email = "member@example.test";
    private const string Username = "member";
    private const string Password = "correct-horse-battery";

    /// <summary>
    /// Проверяет, что корректный пароль подтверждается штатным хешером, зарегистрированным Identity.
    /// </summary>
    /// <returns>Задача проверки успешного пароля.</returns>
    [Fact]
    public async Task VerifyAsync_CorrectPassword_ReturnsTrueUsingRegisteredHasher()
    {
        // Хеш создаётся тем же IPasswordHasher<User>, который разрешён из DI модуля.
        await using AsyncServiceScope scope = CreateScope();
        IPasswordHasher<User> hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = hasher.HashPassword(
            user,
            Password);

        // Верный пароль должен подтвердиться без обращения к базе данных.
        bool result = await verifier.VerifyAsync(
            user,
            Password,
            CancellationToken.None);

        Assert.True(result);
    }

    /// <summary>
    /// Проверяет, что неверный пароль отклоняется штатным хешером Identity.
    /// </summary>
    /// <returns>Задача проверки неверного пароля.</returns>
    [Fact]
    public async Task VerifyAsync_WrongPassword_ReturnsFalse()
    {
        // Пользователь имеет валидный хеш, но введён другой пароль.
        await using AsyncServiceScope scope = CreateScope();
        IPasswordHasher<User> hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = hasher.HashPassword(
            user,
            Password);

        // Неверный пароль не должен проходить проверку.
        bool result = await verifier.VerifyAsync(
            user,
            "different-password",
            CancellationToken.None);

        Assert.False(result);
    }

    /// <summary>
    /// Проверяет, что для неизвестного пользователя вызывается внедрённый хешер с непустым фиктивным хешем.
    /// </summary>
    /// <returns>Задача проверки фиктивной проверки.</returns>
    [Fact]
    public async Task VerifyAsync_UnknownUser_VerifiesAgainstDummyHashAndReturnsFalse()
    {
        // Подменяем только хешер, чтобы зафиксировать факт и аргументы фиктивной проверки.
        var hasher = new RecordingPasswordHasher { Result = PasswordVerificationResult.Success };
        await using AsyncServiceScope scope = CreateScope(hasher);
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();

        // Даже если хешер вернул Success для заглушки, отсутствие пользователя всегда даёт false.
        bool result = await verifier.VerifyAsync(
            null,
            Password,
            CancellationToken.None);

        Assert.False(result);
        Assert.Equal(1, hasher.VerifyCallCount);
        Assert.NotNull(hasher.LastVerifiedSubject);
        Assert.Equal("password-placeholder@identity.invalid", hasher.LastVerifiedSubject.Email);
        Assert.False(string.IsNullOrWhiteSpace(hasher.LastHashedPassword));
        Assert.Equal(Password, hasher.LastProvidedPassword);
        Assert.Equal(1, hasher.VerifyCallCount);
    }

    /// <summary>
    /// Проверяет, что пользователь без хеша проверяется по фиктивному хешу и всегда получает отказ.
    /// </summary>
    /// <returns>Задача проверки записи без хеша.</returns>
    [Fact]
    public async Task VerifyAsync_UserWithoutHash_VerifiesDummyHashAndReturnsFalse()
    {
        // У пользователя нет PasswordHash: проверять реальный хеш невозможно.
        var hasher = new RecordingPasswordHasher { Result = PasswordVerificationResult.Success };
        await using AsyncServiceScope scope = CreateScope(hasher);
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = null;

        // Несмотря на Success от хешера, запись без хеша не может войти.
        bool result = await verifier.VerifyAsync(
            user,
            Password,
            CancellationToken.None);

        Assert.False(result);
        Assert.Equal(1, hasher.VerifyCallCount);
        Assert.NotSame(user, hasher.LastVerifiedSubject);
        Assert.NotNull(hasher.LastHashedSubject);
        Assert.Same(hasher.LastHashedSubject, hasher.LastVerifiedSubject);
        Assert.Null(user.PasswordHash);
        Assert.Equal("placeholder-hash", hasher.LastVerifiedHash);
        Assert.Equal(Password, hasher.LastProvidedPassword);
    }

    /// <summary>
    /// Проверяет, что фиктивный хеш готовится один раз и переиспользуется разными scope.
    /// </summary>
    /// <returns>Задача проверки повторного использования фиктивного хеша.</returns>
    [Fact]
    public async Task VerifyAsync_RepeatedUnknownUsersAcrossScopes_ReusesSingleDummyHash()
    {
        // Один провайдер и один singleton-кеш фиктивного хеша, но два независимых scope.
        var hasher = new RecordingPasswordHasher { Result = PasswordVerificationResult.Failed };
        await using ServiceProvider provider = CreateProvider(hasher);
        await using AsyncServiceScope firstScope = provider.CreateAsyncScope();
        await using AsyncServiceScope secondScope = provider.CreateAsyncScope();
        IPasswordVerifier firstVerifier = firstScope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        IPasswordVerifier secondVerifier = secondScope.ServiceProvider.GetRequiredService<IPasswordVerifier>();

        // Повторные отказы не должны заново хешировать фиктивный пароль.
        Assert.False(await firstVerifier.VerifyAsync(
            null,
            Password,
            CancellationToken.None));
        Assert.False(await firstVerifier.VerifyAsync(
            null,
            Password,
            CancellationToken.None));
        Assert.False(await secondVerifier.VerifyAsync(
            null,
            Password,
            CancellationToken.None));

        Assert.Equal(1, hasher.HashCallCount);
        Assert.Equal(3, hasher.VerifyCallCount);
        Assert.Same(hasher.LastHashedSubject, hasher.LastVerifiedSubject);
        Assert.Equal("placeholder-hash", hasher.LastVerifiedHash);
        Assert.NotSame(firstVerifier, secondVerifier);
    }

    /// <summary>
    /// Проверяет, что две области при одновременном первом обращении используют одну пару для фиктивной проверки.
    /// </summary>
    /// <returns>Задача проверки однократной подготовки пары без общего экземпляра хешера.</returns>
    [Fact]
    public async Task VerifyAsync_ConcurrentFirstUse_CreatesOneDummyPairAcrossScopes()
    {
        // Отдельный хешер в каждой области фиксирует свои вызовы без общих счётчиков.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);
        services.AddScoped<IPasswordHasher<User>>(_ => new RecordingPasswordHasher());
        await using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        await using AsyncServiceScope first = provider.CreateAsyncScope();
        await using AsyncServiceScope second = provider.CreateAsyncScope();
        RecordingPasswordHasher firstHasher =
            Assert.IsType<RecordingPasswordHasher>(first.ServiceProvider.GetRequiredService<IPasswordHasher<User>>());
        RecordingPasswordHasher secondHasher =
            Assert.IsType<RecordingPasswordHasher>(second.ServiceProvider.GetRequiredService<IPasswordHasher<User>>());
        IPasswordVerifier firstVerifier = first.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        IPasswordVerifier secondVerifier = second.ServiceProvider.GetRequiredService<IPasswordVerifier>();

        // Запускаем обе проверки после разрешения зависимостей без предварительного заполнения кеша.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> firstCheck = VerifyAfterSignalAsync(
            firstVerifier,
            start.Task);
        Task<bool> secondCheck = VerifyAfterSignalAsync(
            secondVerifier,
            start.Task);
        start.SetResult();
        bool[] results = await Task.WhenAll(
            firstCheck,
            secondCheck);

        // Создаёт пару только один хешер, а проверку выполняют оба со своим экземпляром хешера.
        Assert.All(
            results,
            result => Assert.False(result));
        Assert.Equal(1, firstHasher.HashCallCount + secondHasher.HashCallCount);
        Assert.Equal(1, firstHasher.VerifyCallCount);
        Assert.Equal(1, secondHasher.VerifyCallCount);

        User? subject = firstHasher.LastHashedSubject ?? secondHasher.LastHashedSubject;

        Assert.NotNull(subject);
        Assert.Same(subject, firstHasher.LastVerifiedSubject);
        Assert.Same(subject, secondHasher.LastVerifiedSubject);
        Assert.Equal("placeholder-hash", firstHasher.LastVerifiedHash);
        Assert.Equal(firstHasher.LastVerifiedHash, secondHasher.LastVerifiedHash);
    }

    /// <summary>
    /// Выполняет фиктивную проверку после общего сигнала старта.
    /// </summary>
    /// <param name="verifier">Проверка пароля из собственной области зависимостей.</param>
    /// <param name="start">Сигнал готовности всех участников.</param>
    /// <returns>Результат проверки отсутствующего пользователя.</returns>
    private static async Task<bool> VerifyAfterSignalAsync(
        IPasswordVerifier verifier,
        Task start)
    {
        // Асинхронно ожидаем общий старт, поскольку сама проверка может завершиться синхронно.
        await start;

        return await verifier.VerifyAsync(
            null,
            Password,
            CancellationToken.None);
    }

    /// <summary>
    /// Проверяет, что <see cref="PasswordVerificationResult.SuccessRehashNeeded"/> считается успешным паролем.
    /// </summary>
    /// <returns>Задача проверки устаревшего, но верного хеша.</returns>
    [Fact]
    public async Task VerifyAsync_SuccessRehashNeeded_ReturnsTrueWithoutMutatingUser()
    {
        // Хешер сообщает, что пароль верен, но сохранённый хеш устарел.
        var hasher = new RecordingPasswordHasher { Result = PasswordVerificationResult.SuccessRehashNeeded };
        await using AsyncServiceScope scope = CreateScope(hasher);
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = "stored-hash";

        // Проверка возвращает истину и не меняет запись: неявного обновления хеша при чтении нет.
        bool result = await verifier.VerifyAsync(
            user,
            Password,
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal("stored-hash", user.PasswordHash);
        Assert.Equal("stored-hash", hasher.LastVerifiedHash);
        Assert.Equal(0, hasher.HashCallCount);
    }

    /// <summary>
    /// Проверяет, что предотменённая операция не доходит до внедрённого хешера.
    /// </summary>
    /// <returns>Задача проверки приоритета отмены.</returns>
    [Fact]
    public async Task VerifyAsync_PreCanceledToken_ThrowsWithoutCallingHasher()
    {
        // Отменяем токен до вызова проверки пароля.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var hasher = new RecordingPasswordHasher();
        await using AsyncServiceScope scope = CreateScope(hasher);
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = "stored-hash";

        // Отмена имеет приоритет над криптографической проверкой.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => verifier.VerifyAsync(
                user,
                Password,
                cancellation.Token));

        Assert.Equal(0, hasher.VerifyCallCount);
        Assert.Equal(0, hasher.HashCallCount);
    }

    /// <summary>
    /// Проверяет, что отмена во время проверки хеша не позволяет вернуть успешный результат.
    /// </summary>
    /// <returns>Задача проверки отмены после хеширования.</returns>
    [Fact]
    public async Task VerifyAsync_CanceledDuringHasherVerification_ThrowsOperationCanceled()
    {
        // Отменяем токен внутри вызова хешера: проверка должна завершиться отменой, а не успехом.
        using var cancellation = new CancellationTokenSource();
        var hasher = new RecordingPasswordHasher { Result = PasswordVerificationResult.Success };
        hasher.OnVerify = cancellation.Cancel;
        await using AsyncServiceScope scope = CreateScope(hasher);
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = "stored-hash";

        // Несмотря на Success от хешера, отменённая операция не возвращает true.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => verifier.VerifyAsync(
                user,
                Password,
                cancellation.Token));

        Assert.Equal(1, hasher.VerifyCallCount);
    }

    /// <summary>
    /// Проверяет, что проверка пароля не обращается к хранилищу и не меняет отслеживаемые сущности.
    /// </summary>
    /// <returns>Задача проверки отсутствия записи в БД.</returns>
    [Fact]
    public async Task VerifyAsync_ValidPassword_DoesNotResolveOrWriteToDatabaseContext()
    {
        // Контекст с недоступной строкой подключения не должен даже создаваться для проверки пароля.
        var hasher = new RecordingPasswordHasher { Result = PasswordVerificationResult.Success };
        await using AsyncServiceScope scope = CreateScope(hasher);
        IPasswordVerifier verifier = scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();
        User user = CreateUser();
        user.PasswordHash = "stored-hash";

        // Успешная проверка не требует записи и возвращает результат сразу.
        bool result = await verifier.VerifyAsync(
            user,
            Password,
            CancellationToken.None);

        Assert.True(result);
        Assert.Equal("stored-hash", user.PasswordHash);
    }

    /// <summary>
    /// Создаёт провайдер с реальной регистрацией модуля и, при необходимости, подменённым хешером.
    /// </summary>
    /// <param name="hasher">Управляемый хешер или <see langword="null"/> для штатного хешера Identity.</param>
    /// <returns>Провайдер зависимостей теста.</returns>
    private static ServiceProvider CreateProvider(RecordingPasswordHasher? hasher = null)
    {
        // Регистрируем модуль с заведомо недоступной БД: проверка пароля не должна открывать соединение.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);

        if (hasher is not null)
        {
            services.AddSingleton<IPasswordHasher<User>>(hasher);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>
    /// Создаёт scope для проверки пароля.
    /// </summary>
    /// <param name="hasher">Управляемый хешер или <see langword="null"/> для штатного хешера Identity.</param>
    /// <returns>Асинхронный scope с разрешёнными зависимостями.</returns>
    private static AsyncServiceScope CreateScope(RecordingPasswordHasher? hasher = null)
    {
        // Каждый тест получает собственный провайдер, чтобы кеш фиктивного хеша не разделялся между тестами.
        return CreateProvider(hasher).CreateAsyncScope();
    }

    /// <summary>
    /// Создаёт активного пользователя с валидным профилем для проверки пароля.
    /// </summary>
    /// <returns>Доменная учётная запись без хеша пароля.</returns>
    private static User CreateUser()
    {
        // Профиль корректен; хеш задаётся тестом отдельно.
        Result<User, OperationError> result = User.Create(
            Email,
            Username,
            "Анна",
            "Тестова",
            patronymic: null,
            _createdAt);

        return Assert.IsType<User>(result.Value);
    }

    /// <summary>
    /// Управляемый <see cref="IPasswordHasher{TUser}"/> для проверки внедрения и фиктивного хеша.
    /// </summary>
    private sealed class RecordingPasswordHasher : IPasswordHasher<User>
    {
        /// <summary>
        /// Возвращает или задаёт результат, который вернёт <see cref="VerifyHashedPassword"/>.
        /// </summary>
        public PasswordVerificationResult Result { get; set; } = PasswordVerificationResult.Failed;

        /// <summary>
        /// Возвращает или задаёт действие, выполняемое во время проверки хеша.
        /// </summary>
        public Action? OnVerify { get; set; }

        /// <summary>
        /// Возвращает количество вызовов хеширования пароля.
        /// </summary>
        public int HashCallCount { get; private set; }

        /// <summary>
        /// Возвращает количество вызовов проверки хеша.
        /// </summary>
        public int VerifyCallCount { get; private set; }

        /// <summary>
        /// Возвращает пароль из последнего вызова <see cref="HashPassword"/>.
        /// </summary>
        public string? LastHashedPassword { get; private set; }

        /// <summary>
        /// Возвращает хеш, переданный в последний вызов <see cref="VerifyHashedPassword"/>.
        /// </summary>
        public string? LastVerifiedHash { get; private set; }

        /// <summary>
        /// Возвращает пароль, переданный в последний вызов <see cref="VerifyHashedPassword"/>.
        /// </summary>
        public string? LastProvidedPassword { get; private set; }

        /// <summary>
        /// Возвращает субъекта последней проверки хеша.
        /// </summary>
        public User? LastVerifiedSubject { get; private set; }

        /// <summary>
        /// Возвращает субъекта, для которого был подготовлен хеш.
        /// </summary>
        public User? LastHashedSubject { get; private set; }

        /// <summary>
        /// Имитирует хеширование фиктивного пароля и возвращает маркерный хеш заглушки.
        /// </summary>
        /// <param name="user">Субъект-заглушка, переданный компонентом фиктивного хеша.</param>
        /// <param name="password">Случайный фиктивный пароль.</param>
        /// <returns>Маркерный хеш <c>placeholder-hash</c>.</returns>
        public string HashPassword(
            User user,
            string password)
        {
            // Фиксируем вызов и переданный пароль, чтобы проверить однократную подготовку заглушки.
            HashCallCount++;
            LastHashedSubject = user;
            LastHashedPassword = password;

            return "placeholder-hash";
        }

        /// <summary>
        /// Фиксирует аргументы проверки и возвращает настроенный результат.
        /// </summary>
        /// <param name="user">Проверяемый субъект.</param>
        /// <param name="hashedPassword">Сохранённый или фиктивный хеш.</param>
        /// <param name="providedPassword">Проверяемый пароль.</param>
        /// <returns>Настроенный тестом результат проверки.</returns>
        public PasswordVerificationResult VerifyHashedPassword(
            User user,
            string hashedPassword,
            string providedPassword)
        {
            // Запоминаем аргументы и при необходимости отменяем операцию во время проверки.
            VerifyCallCount++;
            LastVerifiedSubject = user;
            LastVerifiedHash = hashedPassword;
            LastProvidedPassword = providedPassword;
            OnVerify?.Invoke();

            return Result;
        }
    }
}
