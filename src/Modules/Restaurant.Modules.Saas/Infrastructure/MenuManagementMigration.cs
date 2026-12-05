using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Restaurant.Modules.Saas.Infrastructure;

[DbContext(typeof(SaasDbContext))]
[Migration("20261205000000_MenuManagement")]
public sealed class MenuManagementMigration : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql(Read("Menu.Up.sql"));
    protected override void Down(MigrationBuilder migration) => migration.Sql(Read("Menu.Down.sql"));

    private static string Read(string resource)
    {
        using var stream = typeof(MenuManagementMigration).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing migration resource {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
