using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Restaurant.Modules.Saas.Infrastructure;

[DbContext(typeof(SaasDbContext))]
[Migration("20261207000000_AccessManagement")]
public sealed class AccessManagementMigration : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql(Read("AccessManagement.Up.sql"));
    protected override void Down(MigrationBuilder migration) => migration.Sql(Read("AccessManagement.Down.sql"));

    private static string Read(string resource)
    {
        using var stream = typeof(AccessManagementMigration).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing migration resource {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
