using Anonymizer.Infrastructure.Postgres.DependencyInjection;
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

// Регистрируем инфраструктуру PostgreSQL; источник данных, контекст и UnitOfWork создаёт DI-контейнер.
builder.Services.AddPostgresInfrastructure(connectionString);

// OpenAPI-документ формируется только в Development; в остальных окружениях сервисы не добавляются.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
}

// Собираем приложение после того, как все сервисы и middleware зарегистрированы.
WebApplication app = builder.Build();

// Документ OpenAPI доступен только в Development и не публикуется в production-окружениях.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Health-маршруты подключаются отдельной группой и не зависят от будущих политик rate limiting.
app.MapHealthEndpoints();

// Запускаем хост и передаём управление жизненным циклом ASP.NET Core.
app.Run();
