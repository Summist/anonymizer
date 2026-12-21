using Xunit;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Определяет общую коллекцию тестов Web.Api, которая поднимает один контейнер PostgreSQL.
/// </summary>
[CollectionDefinition("Postgres Web API")]
public sealed class PostgresWebApiCollectionDefinition : ICollectionFixture<PostgresDatabaseFixture>
{
    /// <summary>
    /// Имя коллекции, которым помечаются тестовые классы Web.Api.
    /// </summary>
    public const string Name = "Postgres Web API";
}
