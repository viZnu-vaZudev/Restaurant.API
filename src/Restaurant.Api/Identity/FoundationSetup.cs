using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using Restaurant.Modules.Foundation.Domain;
using Restaurant.Modules.Foundation.Identity;
using Restaurant.Modules.Foundation.Infrastructure;
using Restaurant.Modules.Saas.Infrastructure;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Restaurant.Api.Identity;

public static class FoundationSetup
{
    public static async Task RunAsync(IServiceProvider services, string operation, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        if (operation == "--migrate")
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            await db.Database.MigrateAsync(cancellationToken);
            var saas = scope.ServiceProvider.GetRequiredService<SaasDbContext>();
            await saas.Database.MigrateAsync(cancellationToken);
            await RegisterBffClientAsync(scope.ServiceProvider, cancellationToken);
            return;
        }

        if (!services.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
        {
            throw new InvalidOperationException("Direct user provisioning is available in Development only.");
        }

        await ProvisionDevelopmentUserAsync(scope.ServiceProvider, cancellationToken);
    }

    private static async Task RegisterBffClientAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var manager = services.GetRequiredService<IOpenIddictApplicationManager>();
        var settings = services.GetRequiredService<FoundationIdentitySettings>();
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = FoundationIdentitySettings.ClientId,
            ClientSecret = settings.BffSecret,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "Restaurant Foundation browser backend",
            RedirectUris = { new Uri(settings.Issuer, "/signin-oidc") },
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.ResponseTypes.Code,
                Permissions.Scopes.Profile
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange }
        };
        var existing = await manager.FindByClientIdAsync(FoundationIdentitySettings.ClientId, cancellationToken);
        if (existing is null)
        {
            await manager.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            await manager.UpdateAsync(existing, descriptor, cancellationToken);
        }
    }

    private static async Task ProvisionDevelopmentUserAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<IdentityDbContext>();
        var configuration = services.GetRequiredService<IConfiguration>().GetSection("Foundation:Provision");
        var email = Required("Email");
        var password = Required("Password");
        var displayName = Required("DisplayName");
        if (displayName.Length > 128)
        {
            throw new InvalidOperationException("The display name must be at most 128 characters.");
        }

        var globalAdmin = configuration.GetValue<bool>("GlobalAdmin");
        var authenticator = configuration["AuthenticatorKey"];
        if ((globalAdmin || authenticator is not null) &&
            (authenticator is not { Length: 32 } || !authenticator.All(character => character is >= 'A' and <= 'Z' or >= '2' and <= '7')))
        {
            throw new InvalidOperationException("A 32-character uppercase base32 authenticator key is required for MFA.");
        }

        var users = services.GetRequiredService<UserManager<RestaurantUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var user = new RestaurantUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName,
            TwoFactorEnabled = authenticator is not null
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        Check(await users.CreateAsync(user, password));
        if (authenticator is not null)
        {
            db.Set<IdentityUserToken<Guid>>().Add(new IdentityUserToken<Guid>
            {
                UserId = user.Id,
                LoginProvider = "[AspNetUserStore]",
                Name = "AuthenticatorKey",
                Value = authenticator
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        if (globalAdmin)
        {
            if (!await roles.RoleExistsAsync(FoundationAccess.GlobalAdminRole))
            {
                Check(await roles.CreateAsync(new IdentityRole<Guid>(FoundationAccess.GlobalAdminRole)));
            }

            Check(await users.AddToRoleAsync(user, FoundationAccess.GlobalAdminRole));
        }

        await transaction.CommitAsync(cancellationToken);
        Console.WriteLine(user.Id.ToString("D"));

        string Required(string key) => configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Foundation Provision {key} is required.");
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Identity initialization failed (" +
                string.Join(", ", result.Errors.Select(error => error.Code)) + ").");
        }
    }
}
