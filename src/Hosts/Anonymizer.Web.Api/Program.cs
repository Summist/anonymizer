using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Presentation.DependencyInjection;
using Anonymizer.Infrastructure.DependencyInjection;
using Anonymizer.Infrastructure.Outbox;
using Anonymizer.Infrastructure.Postgres.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;
using Anonymizer.Notifications.Infrastructure.Workers;
using Anonymizer.Web.Api.Configuration;
using Anonymizer.Web.Api.Endpoints.Account;
using Anonymizer.Anonymization.Presentation.DependencyInjection;
using Anonymizer.Web.Api.Endpoints.Health;

// Создаём построитель хоста: он объединяет конфигурацию, логирование и DI.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Читаем обязательную строку подключения из ConnectionStrings:Postgres; секретов в репозитории нет.
string? connectionString = builder.Configuration.GetConnectionString("Postgres");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Не задана строка подключения ConnectionStrings:Postgres. " +
        "Укажите её через user-secrets (dotnet user-secrets set \"ConnectionStrings:Postgres\" \"<строка>\") " +
        "или переменную окружения ConnectionStrings__Postgres.");
}

// Регистрируем инфраструктуру PostgreSQL; источник данных создаёт DI-контейнер.
builder.Services.AddPostgresInfrastructure(connectionString);

// Сессии и публикация событий доступны независимо от отправки писем.
builder.Services.AddIdentityModule(connectionString);
builder.Services.AddIdentityAuthentication();
builder.Services.AddIntegrationEvents();
builder.Services.AddIdentityPresentation();

// Доставку включаем явно после применения миграций обеих схем.
bool notificationsEnabled = builder.Configuration.GetValue<bool>("Notifications:Enabled");
string? publicOrigin = builder.Configuration["Notifications:PublicOrigin"];
bool emailActionsEnabled = notificationsEnabled && publicOrigin is not null;
bool anonymizationEnabled = builder.Configuration.GetValue<bool>("Anonymization:Enabled");

// Ключи принадлежат хосту и могут использоваться разными модулями.
if (anonymizationEnabled && string.IsNullOrWhiteSpace(builder.Configuration["DataProtection:KeysPath"]))
{
    throw new InvalidOperationException("Для Anonymization требуется постоянное хранилище ключей DataProtection.");
}

builder.AddApplicationDataProtection(emailActionsEnabled || anonymizationEnabled);

if (anonymizationEnabled)
{
    builder.Services.AddAnonymizationModule();
    builder.Services.AddAnonymizationWorkflowStorage(connectionString);
    builder.Services.AddAnonymizationPresentation();
    builder.Services.AddAnonymizationWorkflowModule(
        builder.Configuration);
}

if (notificationsEnabled)
{
    SmtpOptions smtp = builder.Configuration.GetRequiredSection("Notifications:Smtp").Get<SmtpOptions>()
        ?? throw new InvalidOperationException("Не заданы параметры почтового сервера.");

    builder.Services.AddNotificationsModule(connectionString);

    // Без публичного адреса сохраняется доставка обычных уведомлений.
    if (publicOrigin is not null)
    {
        builder.Services.AddIdentityEmailActions();
        builder.Services.AddEmailActionLinks(publicOrigin);
    }

    // У исходящих событий и отправки писем независимые попытки и сроки повторов.
    builder.Services.AddIdentityOutboxWorker(new OutboxOptions(
        maxAttempts: 5,
        batchSize: 10,
        pollingInterval: TimeSpan.FromSeconds(1),
        retryBaseDelay: TimeSpan.FromSeconds(10),
        retryMaxDelay: TimeSpan.FromMinutes(5),
        processingTimeout: TimeSpan.FromSeconds(30)));

    builder.Services.AddEmailDeliveryWorker(
        smtp,
        builder.Environment.IsDevelopment());

    // Удаление завершённых писем требует отдельного включения.
    EmailCleanupOptions cleanup = builder.Configuration
        .GetSection("Notifications:Cleanup")
        .Get<EmailCleanupOptions>() ?? new EmailCleanupOptions();

    builder.Services.AddEmailCleanupWorker(cleanup);
}

// OpenAPI-документ формируется только в Development; в остальных окружениях сервисы не добавляются.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
}

// Собираем приложение после того, как все сервисы и middleware зарегистрированы.
WebApplication app = builder.Build();

// Проверяем доступ к старым ключам до запуска обработчиков и приёма запросов.
app.VerifyDataProtectionKeys();

// Документ OpenAPI доступен только в Development и не публикуется в production-окружениях.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Маршрутизация сохраняет приоритет существующих эндпоинтов и их HTTP-методов.
app.UseRouting();

// Публичные файлы WebUI входят в Docker-образ; локальная сборка API может работать без них.
if (Directory.Exists(app.Environment.WebRootPath))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

// Страница 404 обслуживается без проверки сессии, только для неизвестной навигации браузера.
app.UseWebUiNotFoundPage();

// Ограничение частоты применяется только к маршрутам с назначенной политикой.
app.UseRateLimiter();

// Устанавливаем личность запроса до обращения к конвейерам модулей.
app.UseAuthentication();

if (anonymizationEnabled)
{
    app.UseAnonymizationRequestProtection();
    app.UseAuthorization();
    app.MapAnonymizationEndpoints();
}

app.MapHealthEndpoints();
app.MapIdentityEndpoints(emailActionsEnabled);

if (emailActionsEnabled)
{
    app.MapEmailActionPages();
}

// Запускаем хост и передаём управление жизненным циклом ASP.NET Core.
app.Run();
