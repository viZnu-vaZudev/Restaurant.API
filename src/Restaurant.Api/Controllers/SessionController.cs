using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Restaurant.Api.Identity;
using Restaurant.Modules.Foundation.Application;
using Restaurant.Modules.Foundation.Domain;
using Restaurant.Modules.Foundation.Infrastructure;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.RestaurantManagement;

namespace Restaurant.Api.Controllers;

[ApiController]
[Route("api/v1/session")]
[ResponseCache(NoStore = true)]
public sealed class SessionController(
    FoundationService foundation,
    FoundationIdentitySettings settings,
    RuntimeDatabaseGuard databaseGuard,
    SaasTenantService tenants,
    RestaurantProfileService restaurants,
    IAntiforgery antiforgery,
    IOptionsMonitor<OpenIdConnectOptions> oidc,
    ILogger<SessionController> logger) : ControllerBase
{
    [HttpGet]
    public ActionResult<FoundationSession> Get() =>
        User.Identity is { IsAuthenticated: true } principal
            ? Ok(new FoundationSession(true, principal.Name))
            : Ok(new FoundationSession(false, null));

    [HttpGet("login")]
    public async Task<IActionResult> Login([FromQuery] string? app, [FromQuery] string? returnUrl, CancellationToken cancellationToken)
    {
        if (!FoundationAccess.TryParseApp(app, out var target))
        {
            return InvalidApp();
        }

        var landingPath = target.LandingPath();
        if (returnUrl is not null)
        {
            if (!IsAppReturn(returnUrl, landingPath))
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid return URL");
            }
            landingPath = returnUrl;
        }

        if (!settings.HasDatabase || settings.BffSecret is null)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Sign-in unavailable");
        }

        try
        {
            var configuration = oidc.Get(FoundationIdentitySettings.OidcScheme).ConfigurationManager;
            if (configuration is null)
            {
                return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Sign-in unavailable");
            }

            await configuration.GetConfigurationAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (InvalidOperationException)
        {
            logger.LogWarning("The Foundation identity provider configuration could not be obtained.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Sign-in unavailable");
        }

        var properties = new AuthenticationProperties { RedirectUri = new Uri(settings.PublicOrigin, landingPath).AbsoluteUri };
        if (target == FoundationApp.GlobalAdmin)
        {
            properties.Items["identity-app"] = "globalAdmin";
        }

        return Challenge(properties,
            FoundationIdentitySettings.OidcScheme);
    }

    [HttpGet("access")]
    public async Task<IActionResult> Access([FromQuery] string? app, CancellationToken cancellationToken)
    {
        if (!FoundationAccess.TryParseApp(app, out var target))
        {
            return InvalidApp();
        }

        if (User.Identity?.IsAuthenticated != true)
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in required");
        }

        if (await foundation.HasAppAccessAsync(User, target, cancellationToken) ||
            (target == FoundationApp.Portal &&
             ((await databaseGuard.IsSaasIsolatedAsync(cancellationToken) &&
               await tenants.IsTenantOwner(User, cancellationToken)) ||
              (await databaseGuard.IsRestaurantIsolatedAsync(cancellationToken) &&
               await restaurants.HasPortalAccess(User, cancellationToken)))))
        {
            return NoContent();
        }

        return Problem(statusCode: StatusCodes.Status403Forbidden, title: "App access denied");
    }

    [HttpGet("csrf")]
    public ActionResult<CsrfToken> Csrf() =>
        Ok(new CsrfToken(antiforgery.GetAndStoreTokens(HttpContext).RequestToken!));

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid request token");
        }

        await HttpContext.SignOutAsync(FoundationIdentitySettings.BrowserScheme);
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
        return NoContent();
    }

    private ObjectResult InvalidApp() =>
        Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown application");

    private static bool IsAppReturn(string value, string landingPath)
    {
        if (value.Length is 0 or > 4096 || value.Any(character => char.IsControl(character) || character == '\\') ||
            !value.StartsWith(landingPath.TrimEnd('/'), StringComparison.Ordinal))
        {
            return false;
        }

        var path = value.Split('?', '#')[0];
        // Reject encoded path separators and dot segments before URI normalization can change the app boundary.
        var decodedPath = Uri.UnescapeDataString(path);
        if (decodedPath != path || path.Split('/').Any(segment => segment is "." or ".."))
        {
            return false;
        }
        return path == landingPath.TrimEnd('/') || path.StartsWith(landingPath, StringComparison.Ordinal);
    }
}

public sealed record FoundationSession(bool Authenticated, string? DisplayName);
public sealed record CsrfToken(string RequestToken);
