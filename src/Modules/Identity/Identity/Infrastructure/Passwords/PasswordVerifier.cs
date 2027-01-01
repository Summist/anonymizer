using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Domain.Users;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Проверяет пароли штатным хешером Identity, зарегистрированным контейнером ASP.NET Core Identity.
/// </summary>
/// <remarks>
/// Реализация scoped и зависит от <see cref="IPasswordHasher{TUser}"/>, поэтому использует ту же<br/>
/// конфигурацию, что и <c>UserManager&lt;User&gt;.CreateAsync</c> при создании пользователя.<br/>
/// Для неизвестного пользователя или записи без хеша выполняется проверка по фиктивному хешу<br/>
/// через тот же хешер, чтобы вычислительная нагрузка была сопоставима с обычной проверкой.<br/>
/// Проверка не изменяет учётную запись и не сохраняет данные: результат <c>SuccessRehashNeeded</c><br/>
/// считается успешным, но устаревший хеш не перезаписывается неявно при входе.
/// </remarks>
internal sealed class PasswordVerifier : IPasswordVerifier
{
    /// <summary>
    /// Хешер паролей ASP.NET Core Identity.
    /// </summary>
    private readonly IPasswordHasher<User> _hasher;

    /// <summary>
    /// Общий кеш фиктивной пары для проверки отсутствующего пользователя.
    /// </summary>
    private readonly DummyPasswordHashCache _cache;

    /// <summary>
    /// Создаёт проверку паролей с внедрённым хешером Identity и кешем фиктивной пары.
    /// </summary>
    /// <param name="hasher">Штатный хешер паролей, зарегистрированный контейнером Identity.</param>
    /// <param name="cache">Кеш фиктивного пользователя и его хеша.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public PasswordVerifier(
        IPasswordHasher<User> hasher,
        DummyPasswordHashCache cache)
    {
        // Не создаём PasswordHasher вручную: используется реализация и параметры, внедрённые контейнером.
        ArgumentNullException.ThrowIfNull(hasher);
        ArgumentNullException.ThrowIfNull(cache);

        _hasher = hasher;
        _cache = cache;
    }

    /// <inheritdoc />
    public Task<bool> VerifyAsync(
        User? user,
        string password,
        CancellationToken cancellationToken)
    {
        // Отмена до криптографической операции не должна доходить до хешера.
        cancellationToken.ThrowIfCancellationRequested();

        // Отсутствие пользователя или хеша всегда означает отказ, даже если проверка заглушки успешна.
        if (user is null || string.IsNullOrEmpty(user.PasswordHash))
        {
            DummyPasswordHash dummy = _cache.GetOrCreate(_hasher);

            cancellationToken.ThrowIfCancellationRequested();

            _hasher.VerifyHashedPassword(
                dummy.Subject,
                dummy.Value,
                password);

            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(false);
        }

        // Для настоящего пользователя заглушка не создаётся.
        PasswordVerificationResult result = _hasher.VerifyHashedPassword(
            user,
            user.PasswordHash,
            password);

        // Отмена после проверки не позволяет вернуть успешный результат отменённой операции.
        cancellationToken.ThrowIfCancellationRequested();

        // SuccessRehashNeeded подтверждает верный пароль, но устаревший хеш не обновляется при чтении.
        bool verified = result is
            PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;

        return Task.FromResult(verified);
    }
}
