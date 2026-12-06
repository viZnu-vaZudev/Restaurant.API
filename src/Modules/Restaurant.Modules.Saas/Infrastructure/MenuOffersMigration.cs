using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Restaurant.Modules.Saas.Infrastructure;

[DbContext(typeof(SaasDbContext))]
[Migration("20261206000000_MenuOffers")]
public sealed class MenuOffersMigration : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql(Read("MenuOffers.Up.sql"));
    protected override void Down(MigrationBuilder migration) => migration.Sql(Read("MenuOffers.Down.sql"));

    private static string Read(string resource)
    {
        using var stream = typeof(MenuOffersMigration).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing migration resource {resource}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
