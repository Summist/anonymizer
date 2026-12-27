using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Anonymizer.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Добавляет постоянную отметку первичной настройки без хранения секрета или ссылки на пользователя.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261227210000_AddSetupCompletion")]
public sealed class AddSetupCompletion : Migration
{
    /// <summary>Закрывает первичную настройку для баз, в которых уже есть пользователи.</summary>
    /// <param name="migrationBuilder">Построитель операций обновления схемы.</param>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Единственный допустимый ключ — TRUE. Удаление учётных записей не затрагивает эту таблицу.
        migrationBuilder.Sql(
            """
            CREATE TABLE identity.setup_completion (
                completed boolean PRIMARY KEY CHECK (completed)
            );

            INSERT INTO identity.setup_completion (completed)
            SELECT TRUE WHERE EXISTS (SELECT 1 FROM identity.users);
            """);
    }

    /// <summary>Удаляет отметку настройки при возврате к предыдущей схеме.</summary>
    /// <param name="migrationBuilder">Построитель операций отката схемы.</param>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Предыдущая версия определяет состояние настройки только по наличию пользователей.
        migrationBuilder.DropTable(name: "setup_completion", schema: "identity");
    }
}
