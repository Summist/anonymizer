using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Проверяет доступность защищённых данных между независимыми запусками хоста.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WebApiDataProtectionTests : IDisposable
{
    /// <summary>
    /// Изолированный каталог одного теста.
    /// </summary>
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("anonymizer-keys-");

    /// <summary>
    /// Два хоста с общим томом читают одни данные, а отдельный том изолирует их.
    /// </summary>
    [Fact]
    public void Development_SharedDirectory_SurvivesRestartAndIsolatesOtherHosts()
    {
        // Каталог существует до запуска и остаётся после остановки процесса.
        string shared = _directory.CreateSubdirectory("shared").FullName;
        string separate = _directory.CreateSubdirectory("separate").FullName;
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Development");

        string payload;

        using (WebApplicationFactory<Program> first = CreateHost(
            factory,
            shared))
        {
            payload = CreateProtector(first).Protect("test-data");

            Assert.NotEmpty(Directory.GetFiles(
                shared,
                "key-*.xml"));

            using WebApplicationFactory<Program> second = CreateHost(
                factory,
                shared);

            Assert.Equal("test-data", CreateProtector(second).Unprotect(payload));
        }

        // После остановки обоих экземпляров остаются только файлы тома.
        using WebApplicationFactory<Program> restarted = CreateHost(
            factory,
            shared);

        Assert.Equal("test-data", CreateProtector(restarted).Unprotect(payload));

        using WebApplicationFactory<Program> isolated = CreateHost(
            factory,
            separate);

        Assert.Throws<CryptographicException>(() => CreateProtector(isolated).Unprotect(payload));
    }

    /// <summary>
    /// Сертификат защищает ключи на диске и позволяет открыть их после перезапуска.
    /// </summary>
    [Fact]
    public void Production_EncryptedKeys_CanBeReadAfterRestart()
    {
        // Сертификат находится вне каталога ключей и создаётся только для проверки.
        string path = _directory.CreateSubdirectory("keys").FullName;
        string password = Guid.NewGuid().ToString("N");
        string certificate = CreateCertificate(password);
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Production");

        string payload;

        using (WebApplicationFactory<Program> first = CreateHost(
            factory,
            path,
            certificate,
            password))
        {
            payload = CreateProtector(first).Protect("test-data");
        }

        // Секрет в файле ключа должен быть зашифрован.
        string key = Assert.Single(Directory.GetFiles(
            path,
            "key-*.xml"));
        var document = XDocument.Load(key);

        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "encryptedSecret");
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "masterKey");

        using WebApplicationFactory<Program> restarted = CreateHost(
            factory,
            path,
            certificate,
            password);

        Assert.Equal("test-data", CreateProtector(restarted).Unprotect(payload));
    }

    /// <summary>
    /// Подмена сертификата не должна приводить к незаметной потере ранее выданных ссылок.
    /// </summary>
    [Fact]
    public void Production_AnotherCertificate_RejectsUnreadableKeys()
    {
        // Выпускаем ключ и перезапускаем хост с другим действующим сертификатом.
        string path = _directory.CreateSubdirectory("keys").FullName;
        string password = Guid.NewGuid().ToString("N");
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Production");

        using (WebApplicationFactory<Program> first = CreateHost(
            factory,
            path,
            CreateCertificate(password),
            password))
        {
            _ = CreateProtector(first).Protect("test-data");
        }

        using WebApplicationFactory<Program> restarted = CreateHost(
            factory,
            path,
            CreateCertificate(password),
            password);
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => restarted.Services);

        Assert.Contains(
            "сертификат",
            error.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Single(Directory.GetFiles(
            path,
            "key-*.xml"));
    }

    /// <summary>
    /// Открытые ключи разработки нельзя случайно подключить к защищённому окружению.
    /// </summary>
    [Fact]
    public void Production_DevelopmentKeys_RejectsUnencryptedDirectory()
    {
        // Подключение сертификата не меняет файлы, выпущенные до настройки защиты.
        string path = _directory.CreateSubdirectory("keys").FullName;

        using (var development = new WebApiTestFactory(
            "Host=localhost",
            "Development"))
        using (WebApplicationFactory<Program> host = CreateHost(
            development,
            path))
        {
            _ = CreateProtector(host).Protect("test-data");
        }

        string password = Guid.NewGuid().ToString("N");
        string certificate = CreateCertificate(password);
        using var production = new WebApiTestFactory(
            "Host=localhost",
            "Production");
        using WebApplicationFactory<Program> restarted = CreateHost(
            production,
            path,
            certificate,
            password);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => restarted.Services);

        Assert.Contains(
            "незашифрованные",
            error.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Вне разработки хост с одноразовыми ссылками требует постоянного хранилища.
    /// </summary>
    [Fact]
    public void Production_EmailActionsWithoutDirectory_RejectsStartup()
    {
        // Ошибка конфигурации должна возникнуть до подключения обработчиков почты.
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Production");
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(
                "Notifications:Enabled",
                "true");
            builder.UseSetting(
                "Notifications:PublicOrigin",
                "https://example.test");
            builder.UseSetting(
                "DataProtection:KeysPath",
                "");
        });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => host.Services);

        Assert.Contains(
            "DataProtection:KeysPath",
            error.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Каталог ключей без сертификата допустим только при разработке.
    /// </summary>
    [Fact]
    public void Production_MissingCertificate_RejectsStartupBeforeWritingKeys()
    {
        // Хост не должен успеть записать открытый ключ при неполных настройках.
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Production");
        using WebApplicationFactory<Program> host = CreateHost(
            factory,
            _directory.FullName);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => host.Services);

        Assert.Contains(
            "DataProtection:CertificatePath",
            error.Message,
            StringComparison.Ordinal);
        Assert.Empty(_directory.GetFiles());
    }

    /// <summary>
    /// Неверный пароль останавливает запуск без вывода секретов.
    /// </summary>
    [Fact]
    public void Production_InvalidPassword_DoesNotDiscloseSecrets()
    {
        // Оба значения одноразовые и не попадают в конфигурацию проекта.
        string password = Guid.NewGuid().ToString("N");
        string certificate = CreateCertificate(Guid.NewGuid().ToString("N"));
        string path = _directory.CreateSubdirectory("keys").FullName;
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Production");
        using WebApplicationFactory<Program> host = CreateHost(
            factory,
            path,
            certificate,
            password);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => host.Services);

        Assert.DoesNotContain(
            password,
            error.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            certificate,
            error.ToString(),
            StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(path));
    }

    /// <summary>
    /// Непригодный каталог останавливает запуск без подмены хранилища.
    /// </summary>
    [Fact]
    public void Development_UnavailableDirectory_RejectsStartup()
    {
        // Файл на месте каталога воспроизводит отказ на любой платформе.
        string path = Path.Combine(
            _directory.FullName,
            "not-a-directory");
        File.WriteAllText(
            path,
            string.Empty);
        using var factory = new WebApiTestFactory(
            "Host=localhost",
            "Development");
        using WebApplicationFactory<Program> host = CreateHost(
            factory,
            path);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => host.Services);

        Assert.Contains(
            "DataProtection:KeysPath",
            error.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            path,
            error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Выпускает временный сертификат с закрытым ключом для двух тестовых хостов.
    /// </summary>
    /// <param name="password">Одноразовый пароль файла.</param>
    /// <returns>Путь к файлу сертификата.</returns>
    private string CreateCertificate(string password)
    {
        // Сертификат не добавляется в системное хранилище доверенных издателей.
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=example.test",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 certificate = request.CreateSelfSigned(
            now.AddMinutes(-1),
            now.AddDays(1));

        string path = Path.Combine(
            _directory.FullName,
            "certificate.pfx");
        File.WriteAllBytes(
            path,
            certificate.Export(
                X509ContentType.Pfx,
                password));

        return path;
    }

    /// <summary>
    /// Освобождает файлы конкретной проверки.
    /// </summary>
    public void Dispose()
    {
        // Временный каталог создан самим тестом и не используется приложением.
        _directory.Delete(recursive: true);
    }

    /// <summary>
    /// Создаёт отдельный хост с указанным хранилищем.
    /// </summary>
    /// <param name="factory">Фабрика тестового приложения.</param>
    /// <param name="path">Путь к каталогу ключей.</param>
    /// <param name="certificate">Путь к сертификату.</param>
    /// <param name="password">Пароль сертификата.</param>
    /// <returns>Экземпляр приложения.</returns>
    private static WebApplicationFactory<Program> CreateHost(
        WebApiTestFactory factory,
        string path,
        string? certificate = null,
        string? password = null)
    {
        // Настройки действуют только для одного экземпляра приложения.
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(
                "DataProtection:KeysPath",
                path);

            if (certificate is not null)
            {
                builder.UseSetting(
                    "DataProtection:CertificatePath",
                    certificate);
                builder.UseSetting(
                    "DataProtection:CertificatePassword",
                    password);
            }
        });
    }

    /// <summary>
    /// Возвращает средство защиты с одним и тем же тестовым назначением.
    /// </summary>
    /// <param name="host">Текущий экземпляр приложения.</param>
    /// <returns>Защита тестовых данных.</returns>
    private static IDataProtector CreateProtector(WebApplicationFactory<Program> host)
    {
        // Используем только зависимости, зарегистрированные точкой входа приложения.
        return host.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test.restart");
    }
}
