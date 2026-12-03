using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Restaurant.Modules.Foundation.Infrastructure;

namespace Restaurant.Api.Identity;

public sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<IdentityDbContext>();
        builder.UseNpgsql(postgres => postgres.MigrationsHistoryTable("__ef_migrations_history", "identity"));
        builder.UseOpenIddict<Guid>();
        return new IdentityDbContext(builder.Options);
    }
}
