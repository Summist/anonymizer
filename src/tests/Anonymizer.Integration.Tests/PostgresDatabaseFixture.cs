using Npgsql;

using Testcontainers.PostgreSql;

using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Поднимает изолированный PostgreSQL 18 в Docker и готовит тестовую схему с таблицей.
/// </summary>
public sealed class PostgresDatabaseFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    private string? _connectionString;
    private NpgsqlDataSource? _dataSource;

    /// <summary>
    /// Возвращает источник данных запущенного тестового контейнера.
    /// </summary>
    /// <exception cref="InvalidOperationException">Фикстура ещё не запущена или уже освобождена.</exception>
    public NpgsqlDataSource DataSource
    {
        get
        {
            // Источник данных существует только между запуском и освобождением фикстуры.
            return _dataSource ?? throw new InvalidOperationException(
                "Источник данных доступен только после запуска фикстуры и до её освобождения.");
        }
    }

    /// <summary>
    /// Возвращает строку подключения запущенного тестового контейнера.
    /// </summary>
    /// <exception cref="InvalidOperationException">Фикстура ещё не запущена или уже освобождена.</exception>
    public string ConnectionString
    {
        get
        {
            // Строка подключения относится к контейнеру и существует только между его запуском и освобождением.
            return _connectionString ?? throw new InvalidOperationException(
                "Строка подключения доступна только после запуска фикстуры и до её освобождения.");
        }
    }

    /// <summary>
    /// Запускает контейнер PostgreSQL 18 и создаёт тестовую схему с таблицей.
    /// </summary>
    /// <returns>Задача запуска контейнера и подготовки схемы.</returns>
    public async Task InitializeAsync()
    {
        // Передаём образ в конструктор: в Testcontainers 4.17 параметризованный конструктор заменяет устаревший пустой.
        _container = new PostgreSqlBuilder("postgres:18")
            .WithDatabase("anonymizer_test")
            .Build();
        await _container.StartAsync().ConfigureAwait(false);

        // Строка подключения содержит динамический порт контейнера и не хранится в репозитории.
        _connectionString = _container.GetConnectionString();
        _dataSource = NpgsqlDataSource.Create(_connectionString);

        // Создаём только тестовую схему и таблицу; роль и базу создаёт сам контейнер.
        await using NpgsqlConnection connection = await _dataSource.OpenConnectionAsync().ConfigureAwait(false);
        // Первичный ключ отложенный: T15 вставляет дубликат и ждёт ошибки именно на COMMIT.
        await using var command = new NpgsqlCommand(
            """
            CREATE SCHEMA anonymizer_integration;
            CREATE TABLE anonymizer_integration.transaction_probes (
                id integer PRIMARY KEY DEFERRABLE INITIALLY DEFERRED,
                payload text NOT NULL
            );
            """,
            connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Освобождает источник данных и останавливает тестовый контейнер.
    /// </summary>
    /// <returns>Задача освобождения ресурсов фикстуры.</returns>
    public async Task DisposeAsync()
    {
        try
        {
            // Сначала закрываем пул соединений, чтобы контейнер не ждал активных клиентов.
            if (_dataSource is not null)
            {
                await _dataSource.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            // Строка подключения относится к остановленному контейнеру и больше не должна отдаваться.
            _connectionString = null;

            // Контейнер останавливаем даже при ошибке освобождения источника данных.
            if (_container is not null)
            {
                await _container.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
