using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Restaurant.Modules.Foundation.Infrastructure;

public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options)
    : IdentityDbContext<Identity.RestaurantUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<LoginAudit> LoginAudits => Set<LoginAudit>();
    public DbSet<BffTicket> BffTickets => Set<BffTicket>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.HasDefaultSchema("identity");
        model.Entity<Identity.RestaurantUser>().ToTable("users");
        model.Entity<IdentityRole<Guid>>().ToTable("roles");
        model.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        model.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        model.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        model.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        model.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        model.Entity<Identity.RestaurantUser>().Property(user => user.DisplayName).HasMaxLength(128);

        model.Entity<LoginAudit>(entity =>
        {
            entity.ToTable("login_audit", "audit");
            entity.Property(audit => audit.Outcome).HasMaxLength(40);
            entity.HasIndex(audit => new { audit.UserId, audit.OccurredAt });
        });

        model.Entity<BffTicket>(entity =>
        {
            entity.ToTable("bff_sessions");
            entity.Property(ticket => ticket.Id).HasMaxLength(64);
            entity.HasIndex(ticket => ticket.ExpiresAt);
            entity.HasOne<Identity.RestaurantUser>().WithMany()
                .HasForeignKey(ticket => ticket.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        foreach (var entity in model.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null)
            {
                continue;
            }

            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            entity.SetTableName(SnakeCase(table));
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(SnakeCase(property.GetColumnName(store) ?? property.Name));
            }
        }
    }

    private static string SnakeCase(string value) =>
        string.Concat(value.Select((character, index) =>
            char.IsUpper(character)
                ? (index > 0 ? "_" : "") + char.ToLowerInvariant(character)
                : character.ToString()));
}

public sealed class LoginAudit
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid? UserId { get; init; }
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public required string Outcome { get; init; }
}

public sealed class BffTicket
{
    public required string Id { get; init; }
    public Guid UserId { get; init; }
    public required byte[] ProtectedTicket { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
