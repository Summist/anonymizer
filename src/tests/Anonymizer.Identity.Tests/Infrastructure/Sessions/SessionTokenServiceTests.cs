using System.Security.Cryptography;
using System.Text;

using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Application.Sessions;
using Anonymizer.Identity.Infrastructure.DependencyInjection;

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Identity.Tests.Infrastructure.Sessions;

/// <summary>
/// Проверяет реальный сервис непрозрачных токенов серверных сессий без обращения к базе данных.
/// </summary>
public sealed class SessionTokenServiceTests
{
    private const string UnusedConnectionString =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1";

    /// <summary>
    /// Проверяет, что сервис выпускает независимые 32-байтовые base64url-токены допустимого формата.
    /// </summary>
    [Fact]
    public void Issue_CalledTwice_ReturnsDistinctValidOpaqueTokens()
    {
        // Сервис разрешается из реальной регистрации модуля как singleton.
        using ServiceProvider provider = CreateProvider();
        ISessionTokenService tokens = provider.GetRequiredService<ISessionTokenService>();

        // Два вызова не должны повторять токен, а каждый токен кодирует ровно 32 случайных байта.
        string first = tokens.Issue();
        string second = tokens.Issue();

        Assert.NotEqual(first, second);
        Assert.True(SessionTokenFormat.IsValid(first));
        Assert.True(SessionTokenFormat.IsValid(second));

        byte[] bytes = WebEncoders.Base64UrlDecode(first);

        Assert.Equal(32, bytes.Length);
        Assert.Equal(first, WebEncoders.Base64UrlEncode(bytes));
    }

    /// <summary>
    /// Проверяет, что хеш токена совпадает с SHA-256 в UTF-8 нижнем hex и не зависит от повторного выпуска.
    /// </summary>
    [Fact]
    public void Hash_RawToken_ReturnsLowercaseSha256Hex()
    {
        // Хешируем строку из запроса, включая её регистр: хеш используется как ключ поиска.
        using ServiceProvider provider = CreateProvider();
        ISessionTokenService tokens = provider.GetRequiredService<ISessionTokenService>();
        string issued = tokens.Issue();

        // Ожидаемый хеш вычисляется независимо стандартным SHA-256.
        string expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(issued)));
        string actual = tokens.Hash(issued);

        Assert.Equal(expected, actual);
        Assert.Equal(64, actual.Length);
        Assert.Equal(actual, actual.ToLowerInvariant());
    }

    /// <summary>
    /// Проверяет, что хеширование учитывает регистр и отвергает пустой или отсутствующий токен.
    /// </summary>
    [Fact]
    public void Hash_InvalidInput_ThrowsArgumentException()
    {
        // Контракт сервиса требует непустую строку токена.
        using ServiceProvider provider = CreateProvider();
        ISessionTokenService tokens = provider.GetRequiredService<ISessionTokenService>();
        string issued = tokens.Issue();

        // Регистр является частью токена и меняет хеш.
        Assert.NotEqual(tokens.Hash(issued), tokens.Hash(issued.ToUpperInvariant()));
        Assert.Throws<ArgumentNullException>(() => tokens.Hash(null!));
        Assert.Throws<ArgumentException>(() => tokens.Hash(string.Empty));
    }

    /// <summary>
    /// Создаёт контейнер с реальной регистрацией модуля и недоступной базой.
    /// </summary>
    /// <returns>Провайдер зависимостей теста.</returns>
    private static ServiceProvider CreateProvider()
    {
        // Сервис токенов не обращается к БД; строгая проверка scopes не должна требовать подключения.
        var services = new ServiceCollection();
        services.AddIdentityModule(UnusedConnectionString);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
