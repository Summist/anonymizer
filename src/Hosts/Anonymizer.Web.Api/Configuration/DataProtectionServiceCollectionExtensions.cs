using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Logging.Abstractions;

namespace Anonymizer.Web.Api.Configuration;

/// <summary>
/// Настраивает общее хранилище ключей экземпляров приложения.
/// </summary>
internal static class DataProtectionServiceCollectionExtensions
{
    /// <summary>
    /// Подключает постоянный каталог и защиту ключей сертификатом до запуска фоновых служб.
    /// </summary>
    /// <param name="builder">Построитель приложения с настройками окружения.</param>
    /// <param name="emailActionsEnabled">Хост выпускает и принимает одноразовые ссылки.</param>
    /// <exception cref="InvalidOperationException">Хранилище или сертификат недоступны.</exception>
    internal static void AddApplicationDataProtection(
        this WebApplicationBuilder builder,
        bool emailActionsEnabled)
    {
        // При локальном запуске без явного каталога сохраняем стандартное хранилище платформы.
        IConfigurationSection settings = builder.Configuration.GetSection("DataProtection");
        string? path = settings["KeysPath"];
        string? certificatePath = settings["CertificatePath"];
        string? password = settings["CertificatePassword"];

        bool isDevelopment = builder.Environment.IsDevelopment();
        bool requiresStorage = emailActionsEnabled && !isDevelopment;
        bool certificateConfigured = certificatePath is not null || password is not null;
        bool storageConfigured = path is not null || certificateConfigured;

        if (!requiresStorage && !storageConfigured)
        {
            return;
        }

        // Имя приложения не зависит от пути установки или идентификатора контейнера.
        DirectoryInfo directory = GetWritableDirectory(path);

        IDataProtectionBuilder protection = builder.Services.AddDataProtection()
            .SetApplicationName("Anonymizer")
            .PersistKeysToFileSystem(directory);

        if (!isDevelopment || certificateConfigured)
        {
            RequireEncryptedKeys(directory);

            X509Certificate2 certificate = LoadCertificate(
                certificatePath,
                password);

            protection.ProtectKeysWithCertificate(certificate);
        }
    }

    /// <summary>
    /// Проверяет доступность ранее выпущенных ключей до запуска приложения.
    /// </summary>
    /// <param name="app">Хост с настроенным хранилищем.</param>
    /// <exception cref="InvalidOperationException">Сертификат не открывает ранее созданные ключи.</exception>
    internal static void VerifyDataProtectionKeys(this WebApplication app)
    {
        // Локальным хранилищем без явного пути управляет сама платформа.
        if (app.Configuration["DataProtection:KeysPath"] is null)
        {
            return;
        }

        // Чтение описания заставляет платформу открыть ключ до автоматического выпуска нового.
        IKeyManager manager = app.Services.GetRequiredService<IKeyManager>();

        try
        {
            foreach (IKey key in manager.GetAllKeys())
            {
                if (!key.IsRevoked)
                {
                    _ = key.Descriptor;
                }
            }
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Не удалось открыть ключи защиты данных. Проверьте сертификат.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
        {
            throw new InvalidOperationException("Не удалось прочитать хранилище DataProtection:KeysPath.");
        }
    }

    /// <summary>
    /// Проверяет доступ к каталогу без изменения существующих ключей.
    /// </summary>
    /// <param name="path">Абсолютный путь из настроек хоста.</param>
    /// <returns>Доступный для записи каталог ключей.</returns>
    /// <exception cref="InvalidOperationException">Путь не задан или запись невозможна.</exception>
    private static DirectoryInfo GetWritableDirectory(string? path)
    {
        // Отсутствующий том нельзя незаметно заменить папкой внутри контейнера.
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            throw new InvalidOperationException("Укажите существующий каталог по абсолютному пути в DataProtection:KeysPath.");
        }

        try
        {
            // Проверяем право записи и при наличии действующих ключей. Файл удалится при закрытии.
            string probe = Path.Combine(
                path,
                Path.GetRandomFileName());

            using var stream = new FileStream(
                probe,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                options: FileOptions.DeleteOnClose);

            return new DirectoryInfo(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Нет доступа к записи в каталог DataProtection:KeysPath.");
        }
    }

    /// <summary>
    /// Загружает действующий сертификат с закрытым ключом из защищённого файла.
    /// </summary>
    /// <param name="path">Абсолютный путь к файлу сертификата.</param>
    /// <param name="password">Пароль из хранилища секретов.</param>
    /// <returns>Сертификат для защиты ключей на диске.</returns>
    /// <exception cref="InvalidOperationException">Сертификат не задан, недоступен или непригоден.</exception>
    private static X509Certificate2 LoadCertificate(
        string? path,
        string? password)
    {
        // Неполные настройки не должны приводить к хранению открытых ключей.
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Укажите DataProtection:CertificatePath и DataProtection:CertificatePassword для защиты ключей.");
        }

        try
        {
            // Не создаём дополнительную копию закрытого ключа в профиле пользователя.
            X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12FromFile(
                path,
                password,
                X509KeyStorageFlags.EphemeralKeySet);

            using RSA? privateKey = certificate.GetRSAPrivateKey();
            DateTime now = DateTime.UtcNow;
            bool validNow = now >= certificate.NotBefore.ToUniversalTime() && now < certificate.NotAfter.ToUniversalTime();

            if (privateKey is null || !validNow)
            {
                certificate.Dispose();
                throw new InvalidOperationException("Для защиты ключей нужен действующий сертификат с закрытым ключом RSA.");
            }

            return certificate;
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Текст ошибки провайдера может раскрыть путь к секрету.
            throw new InvalidOperationException("Не удалось загрузить сертификат защиты ключей. Проверьте файл и пароль.");
        }
    }

    /// <summary>
    /// Исключает повторное использование каталога с открытыми ключами разработки.
    /// </summary>
    /// <param name="directory">Каталог постоянного хранилища.</param>
    /// <exception cref="InvalidOperationException">Существующие ключи не защищены или не читаются.</exception>
    private static void RequireEncryptedKeys(DirectoryInfo directory)
    {
        // Сертификат защищает только новые ключи. Ранее созданные файлы не перезаписываются.
        var repository = new FileSystemXmlRepository(
            directory,
            NullLoggerFactory.Instance);

        try
        {
            foreach (XElement element in repository.GetAllElements())
            {
                if (element.Name != "key")
                {
                    continue;
                }

                bool encrypted = element.Descendants().Any(node => node.Name.LocalName == "encryptedSecret");

                if (!encrypted)
                {
                    throw new InvalidOperationException("В каталоге DataProtection:KeysPath есть незашифрованные ключи.");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException)
        {
            throw new InvalidOperationException("Не удалось прочитать хранилище DataProtection:KeysPath.");
        }
    }
}
