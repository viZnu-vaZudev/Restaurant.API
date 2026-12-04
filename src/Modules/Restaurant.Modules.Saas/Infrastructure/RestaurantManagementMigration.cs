using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Restaurant.Modules.Saas.Infrastructure;

[DbContext(typeof(SaasDbContext))]
[Migration("20261204000000_RestaurantManagement")]
public sealed class RestaurantManagementMigration : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql(Read("Restaurant.Up.sql"));
    protected override void Down(MigrationBuilder migration) => migration.Sql(Read("Restaurant.Down.sql"));

    private static string Read(string resource)
    {
        using var stream = typeof(RestaurantManagementMigration).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing migration resource {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
