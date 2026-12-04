using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Restaurant.Modules.Saas.Infrastructure;

public sealed class SaasDbContext(DbContextOptions<SaasDbContext> options) : DbContext(options);

[DbContext(typeof(SaasDbContext))]
[Migration("20261203000000_SaasManagement")]
public sealed class SaasManagementMigration : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql(Read("Saas.Up.sql"));
    protected override void Down(MigrationBuilder migration) => migration.Sql(Read("Saas.Down.sql"));

    private static string Read(string resource)
    {
        using var stream = typeof(SaasManagementMigration).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing migration resource {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
