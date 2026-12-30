using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Npgsql;
using Restaurant.Modules.Foundation.Domain;
using Restaurant.Modules.Foundation.Identity;
using Restaurant.Modules.Foundation.Infrastructure;

namespace Restaurant.Api.Identity;

public sealed record FoundationIdentitySettings(Uri Issuer, string? BffSecret, bool HasDatabase)
{
    public Uri PublicOrigin { get; init; } = Issuer;
    public Uri CallbackUri => new(PublicOrigin, "/signin-oidc");
    public const string BrowserScheme = "FoundationBff";
    public const string OidcScheme = "FoundationOidc";
    public const string ClientId = "restaurant-foundation-bff";
    public const string SecurityStampClaim = "urn:restaurant:foundation:security-stamp";
    public const string IdentityMfaClaim = "amr";
}

public static class FoundationIdentityRegistration
{
    public static void AddFoundationIdentity(
        this IServiceCollection services,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        bool initialization)
    {
        var section = configuration.GetSection("Foundation");
        var runtimeConnection = configuration.GetConnectionString("Foundation");
        var migrationConnection = configuration.GetConnectionString("FoundationMigration");
        var connectionString = initialization
            ? migrationConnection ?? throw new InvalidOperationException("FoundationMigration connection is required.")
            : runtimeConnection;
        var issuerValue = section["Issuer"] ?? (environment.IsDevelopment() ? "https://localhost:7044/" : null);
        if (!Uri.TryCreate(issuerValue, UriKind.Absolute, out var issuer) ||
            issuer.Scheme != Uri.UriSchemeHttps || issuer.AbsolutePath != "/" ||
            issuer.Query.Length != 0 || issuer.Fragment.Length != 0 || issuer.UserInfo.Length != 0)
        {
            throw new InvalidOperationException("Foundation Issuer must be an HTTPS origin ending in a slash.");
        }

        var publicOriginValue = section["PublicOrigin"] ?? issuer.AbsoluteUri;
        if (!Uri.TryCreate(publicOriginValue, UriKind.Absolute, out var publicOrigin) ||
            publicOrigin.Scheme != Uri.UriSchemeHttps || publicOrigin.AbsolutePath != "/" ||
            publicOrigin.Query.Length != 0 || publicOrigin.Fragment.Length != 0 || publicOrigin.UserInfo.Length != 0)
        {
            throw new InvalidOperationException("Foundation PublicOrigin must be an HTTPS origin ending in a slash.");
        }
        if (!string.Equals(publicOrigin.Host, issuer.Host, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Foundation PublicOrigin and Issuer must use the same host for secure browser sign-out.");
        }

        var clientSecret = section["BffSecret"];
        if ((!environment.IsDevelopment() || initialization) && clientSecret is not { Length: >= 32 })
        {
            throw new InvalidOperationException("Set Foundation BffSecret using a high-entropy runtime secret.");
        }

        if (clientSecret is { Length: < 32 })
        {
            throw new InvalidOperationException("Foundation BffSecret must be at least 32 characters.");
        }

        var settings = new FoundationIdentitySettings(issuer, clientSecret, !string.IsNullOrWhiteSpace(connectionString))
        {
            PublicOrigin = publicOrigin
        };
        services.AddSingleton(settings);
        services.AddSingleton(_ => NpgsqlDataSource.Create(settings.HasDatabase ? connectionString! :
            "Host=127.0.0.1;Port=1;Database=unconfigured;Timeout=1;Command Timeout=2"));
        services.AddDbContext<IdentityDbContext>((provider, options) =>
        {
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(), postgres =>
                postgres.MigrationsHistoryTable("__ef_migrations_history", "identity"));
            options.UseOpenIddict<Guid>();
        });

        var dataProtection = services.AddDataProtection().SetApplicationName("Restaurant.Foundation");
        if (section["DataProtectionPath"] is { Length: > 0 } keyDirectory)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
        }

        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrWhiteSpace(section["DataProtectionPath"]))
            {
                throw new InvalidOperationException("Foundation DataProtectionPath is required.");
            }

            dataProtection.ProtectKeysWithCertificate(LoadCertificate(section, "DataProtection"));
        }
        else if (string.IsNullOrWhiteSpace(section["DataProtectionPath"]))
        {
            dataProtection.UseEphemeralDataProtectionProvider();
        }

        services.AddIdentity<RestaurantUser, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedEmail = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Password.RequiredLength = 12;
                options.Tokens.AuthenticatorTokenProvider = TokenOptions.DefaultAuthenticatorProvider;
            })
            .AddEntityFrameworkStores<IdentityDbContext>()
            .AddDefaultTokenProviders();
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.Zero;
            options.OnRefreshingPrincipal = context =>
            {
                if (context.CurrentPrincipal?.HasClaim(FoundationIdentitySettings.IdentityMfaClaim, "mfa") == true &&
                    context.NewPrincipal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim(FoundationIdentitySettings.IdentityMfaClaim, "mfa"));
                }

                return Task.CompletedTask;
            };
        });
        services.ConfigureApplicationCookie(options =>
        {
            SetCookie(options, "__Host-restaurant-identity");
            options.LoginPath = "/identity/sign-in";
            options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            options.Events.OnSigningIn = async context =>
            {
                var principal = context.Principal!;
                var database = context.HttpContext.RequestServices.GetRequiredService<IdentityDbContext>();
                database.LoginAudits.Add(new LoginAudit
                {
                    UserId = Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!),
                    Outcome = principal.HasClaim(FoundationIdentitySettings.IdentityMfaClaim, "mfa")
                        ? "sign-in-mfa" : "sign-in"
                });
                await database.SaveChangesAsync(context.HttpContext.RequestAborted);
            };
        });
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
        {
            SetCookie(options, "__Host-restaurant-mfa-challenge");
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });

        services.AddSingleton<DatabaseTicketStore>();
        services.AddSingleton<IPostConfigureOptions<CookieAuthenticationOptions>, FoundationCookieOptions>();
        services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = FoundationIdentitySettings.BrowserScheme;
                options.DefaultChallengeScheme = FoundationIdentitySettings.BrowserScheme;
                options.DefaultForbidScheme = FoundationIdentitySettings.BrowserScheme;
            })
            .AddCookie(FoundationIdentitySettings.BrowserScheme, options =>
            {
                SetCookie(options, "__Host-restaurant-session");
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = false;
                options.Events.OnValidatePrincipal = ValidateBrowserPrincipal;
            })
            .AddOpenIdConnect(FoundationIdentitySettings.OidcScheme, options =>
            {
                options.Authority = issuer.AbsoluteUri;
                options.ClientId = FoundationIdentitySettings.ClientId;
                options.ClientSecret = clientSecret;
                options.SignInScheme = FoundationIdentitySettings.BrowserScheme;
                options.CallbackPath = "/signin-oidc";
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.SaveTokens = true;
                options.MapInboundClaims = false;
                options.DisableTelemetry = true;
                options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                if (environment.IsDevelopment() && section["BackchannelCaPath"] is { Length: > 0 } root)
                {
                    var certificate = X509CertificateLoader.LoadCertificateFromFile(root);
                    var handler = new SocketsHttpHandler
                    {
                        UseProxy = false
                    };
                    handler.SslOptions.CertificateChainPolicy = new X509ChainPolicy
                    {
                        TrustMode = X509ChainTrustMode.CustomRootTrust,
                        CustomTrustStore = { certificate }
                    };
                    options.BackchannelHttpHandler = handler;
                }
                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = settings.CallbackUri.AbsoluteUri;
                    // Presentation only: never used for application access or claims.
                    if (context.Properties.Items.TryGetValue("identity-app", out var app) && app == "globalAdmin")
                    {
                        var theme = context.Request.Cookies["easymenu-admin-theme"];
                        context.ProtocolMessage.SetParameter("identity_app", theme switch
                        {
                            "light" => "globalAdmin-light",
                            "dark" => "globalAdmin-dark",
                            _ => "globalAdmin"
                        });
                    }
                    return Task.CompletedTask;
                };
                options.Events.OnAuthorizationCodeReceived = context =>
                {
                    context.TokenEndpointRequest!.RedirectUri = settings.CallbackUri.AbsoluteUri;
                    return Task.CompletedTask;
                };
                options.Events.OnTokenValidated = context =>
                {
                    var sourcePrincipal = context.Principal!;
                    if (!Guid.TryParse(sourcePrincipal.FindFirstValue("sub"), out var userId) ||
                        sourcePrincipal.FindFirstValue(FoundationIdentitySettings.SecurityStampClaim) is not { Length: > 0 } stamp)
                    {
                        context.Fail("The identity response was incomplete.");
                        return Task.CompletedTask;
                    }

                    var claims = new List<Claim>
                    {
                        new(ClaimTypes.NameIdentifier, userId.ToString("D")),
                        new(ClaimTypes.Name, sourcePrincipal.FindFirstValue("name") ?? ""),
                        new(FoundationIdentitySettings.SecurityStampClaim, stamp)
                    };
                    claims.AddRange(sourcePrincipal.FindAll("role").Select(role => new Claim(ClaimTypes.Role, role.Value)));
                    if (sourcePrincipal.HasClaim(FoundationIdentitySettings.IdentityMfaClaim, "mfa"))
                    {
                        claims.Add(new Claim(FoundationAccess.MfaClaim, "true"));
                    }

                    context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                        claims, FoundationIdentitySettings.BrowserScheme));
                    return Task.CompletedTask;
                };
                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorization();

        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<IdentityDbContext>()
                .ReplaceDefaultEntities<Guid>())
            .AddServer(options =>
            {
                options.SetIssuer(issuer)
                    .SetAuthorizationEndpointUris("/connect/authorize")
                    .SetTokenEndpointUris("/connect/token")
                    .AllowAuthorizationCodeFlow()
                    .RequireProofKeyForCodeExchange()
                    .RegisterScopes("profile")
                    .SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(3))
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(10));
                if (environment.IsDevelopment())
                {
                    options.AddEphemeralSigningKey().AddEphemeralEncryptionKey();
                }
                else
                {
                    options.AddSigningCertificate(LoadCertificate(section, "Signing"))
                        .AddEncryptionCertificate(LoadCertificate(section, "Encryption"));
                }

                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough();
            });
    }

    private static async Task ValidateBrowserPrincipal(CookieValidatePrincipalContext context)
    {
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<RestaurantUser>>();
        var user = context.Principal is null ? null : await users.GetUserAsync(context.Principal);
        var recordedStamp = context.Principal?.FindFirstValue(FoundationIdentitySettings.SecurityStampClaim);
        if (user is null || !user.IsActive || await users.IsLockedOutAsync(user) ||
            !string.Equals(recordedStamp, await users.GetSecurityStampAsync(user), StringComparison.Ordinal) ||
            (context.Principal!.IsInRole(FoundationAccess.GlobalAdminRole) &&
             (!await users.IsInRoleAsync(user, FoundationAccess.GlobalAdminRole) ||
              !await users.GetTwoFactorEnabledAsync(user))))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(FoundationIdentitySettings.BrowserScheme);
        }
    }

    private static X509Certificate2 LoadCertificate(IConfiguration config, string purpose)
    {
        var path = config[$"{purpose}CertificatePath"];
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException($"Foundation {purpose}CertificatePath is required.");
        }

        return X509CertificateLoader.LoadPkcs12FromFile(
            path, config[$"{purpose}CertificatePassword"], X509KeyStorageFlags.EphemeralKeySet);
    }

    private static void SetCookie(CookieAuthenticationOptions options, string name)
    {
        options.Cookie.Name = name;
        options.Cookie.Path = "/";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.SlidingExpiration = false;
    }

    private sealed class FoundationCookieOptions(DatabaseTicketStore tickets)
        : IPostConfigureOptions<CookieAuthenticationOptions>
    {
        public void PostConfigure(string? name, CookieAuthenticationOptions options)
        {
            if (name == FoundationIdentitySettings.BrowserScheme || name == IdentityConstants.ApplicationScheme)
            {
                options.SessionStore = tickets;
            }
        }
    }
}
