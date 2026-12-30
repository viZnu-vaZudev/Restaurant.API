using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Restaurant.Api.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Restaurant.Api.Identity;

namespace Restaurant.Api.Tests;

public sealed class FoundationRedirectTests
{
    [Theory]
    [InlineData(null, "https://localhost:7443/", "globalAdmin", null, "global-admin/")]
    [InlineData("https://localhost:4200/", "https://localhost:4200/", "globalAdmin", "/global-admin/tenants?page=2", "global-admin/tenants?page=2")]
    [InlineData("https://localhost:4200/", "https://localhost:4200/", "portal", null, "portal/")]
    [InlineData("https://localhost:4200/", "https://localhost:4200/", "globalAdmin", "/global-admin/tenants?page=2#details", "global-admin/tenants?page=2#details")]
    public async Task Login_uses_configured_callback_and_landing_even_with_untrusted_headers(
        string? publicOrigin, string expectedOrigin, string app, string? returnUrl, string expectedPath)
    {
        using var factory = CreateFactory(publicOrigin);
        using var scope = factory.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("untrusted.example");
        http.Request.Headers["X-Forwarded-Host"] = "untrusted.example";
        var controller = ActivatorUtilities.CreateInstance<SessionController>(scope.ServiceProvider);
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        var result = Assert.IsType<ChallengeResult>(await controller.Login(app, returnUrl, CancellationToken.None));
        await result.ExecuteResultAsync(new ActionContext(http, new RouteData(), new ActionDescriptor()));
        Assert.Equal(StatusCodes.Status302Found, http.Response.StatusCode);
        var query = QueryHelpers.ParseQuery(new Uri(http.Response.Headers.Location.ToString()).Query);
        Assert.Equal(expectedOrigin + "signin-oidc", query["redirect_uri"].ToString());
        if (app == "globalAdmin") Assert.Equal("globalAdmin", query["identity_app"].ToString());
        else Assert.False(query.ContainsKey("identity_app"));
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        var options = factory.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FoundationIdentitySettings.OidcScheme);
        var properties = options.StateDataFormat.Unprotect(query["state"]!);
        Assert.Equal(expectedOrigin + expectedPath, properties!.RedirectUri);
        Assert.All(http.Response.Headers.SetCookie, cookie =>
        {
            Assert.Contains("; secure", cookie!, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("; httponly", cookie!, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("light", "globalAdmin-light")]
    [InlineData("dark", "globalAdmin-dark")]
    [InlineData("invalid", "globalAdmin")]
    public async Task Identity_theme_cookie_is_cosmetic_and_allowlisted(string theme, string expected)
    {
        using var factory = CreateFactory(null);
        var options = factory.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FoundationIdentitySettings.OidcScheme);
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = "easymenu-admin-theme=" + theme;
        var properties = new AuthenticationProperties();
        properties.Items["identity-app"] = "globalAdmin";
        var context = new RedirectContext(http,
            new AuthenticationScheme(FoundationIdentitySettings.OidcScheme, null, typeof(OpenIdConnectHandler)),
            options, properties) { ProtocolMessage = new OpenIdConnectMessage() };
        await options.Events.RedirectToIdentityProvider(context);
        Assert.Equal(expected, context.ProtocolMessage.GetParameter("identity_app"));
    }

    [Theory]
    [InlineData("https://untrusted.example/")]
    [InlineData("//untrusted.example/")]
    [InlineData("/portal/")]
    [InlineData("/global-administrator/")]
    [InlineData("/global-admin/../portal/")]
    [InlineData("/global-admin/%2e%2e/portal/")]
    [InlineData("/global-admin/\\untrusted.example/")]
    [InlineData("/global-admin/\r\nLocation: evil")]
    public async Task Login_rejects_return_urls_outside_selected_app(string returnUrl)
    {
        using var factory = CreateFactory("https://localhost:4200/");
        using var scope = factory.Services.CreateScope();
        var controller = ActivatorUtilities.CreateInstance<SessionController>(scope.ServiceProvider);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        var response = Assert.IsType<ObjectResult>(await controller.Login("globalAdmin", returnUrl, CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Code_redemption_uses_same_configured_callback_as_authorization()
    {
        using var factory = CreateFactory("https://localhost:4200/");
        var options = factory.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(FoundationIdentitySettings.OidcScheme);
        var context = new AuthorizationCodeReceivedContext(new DefaultHttpContext(),
            new AuthenticationScheme(FoundationIdentitySettings.OidcScheme, null, typeof(OpenIdConnectHandler)),
            options, new AuthenticationProperties())
        {
            TokenEndpointRequest = new OpenIdConnectMessage { RedirectUri = "https://backend.example/signin-oidc" }
        };
        await options.Events.AuthorizationCodeReceived(context);
        Assert.Equal("https://localhost:4200/signin-oidc", context.TokenEndpointRequest.RedirectUri);
    }

    [Theory]
    [InlineData("http://localhost:4200/")]
    [InlineData("https://trusted.example/path")]
    [InlineData("https://trusted.example/?redirect=evil")]
    [InlineData("https://trusted.example/#fragment")]
    [InlineData("https://user@trusted.example/")]
    [InlineData("//untrusted.example/")]
    [InlineData("https://other.example/")]
    public void Invalid_public_origin_fails_startup(string origin)
    {
        using var factory = CreateFactory(origin);
        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Session_and_mfa_expiry_remain_bounded_without_sliding()
    {
        using var factory = CreateFactory(null);
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        Assert.Equal(TimeSpan.FromHours(8), options.Get(FoundationIdentitySettings.BrowserScheme).ExpireTimeSpan);
        Assert.Equal(TimeSpan.FromMinutes(10), options.Get(IdentityConstants.ApplicationScheme).ExpireTimeSpan);
        Assert.Equal(TimeSpan.FromMinutes(5), options.Get(IdentityConstants.TwoFactorUserIdScheme).ExpireTimeSpan);
        foreach (var scheme in new[] { FoundationIdentitySettings.BrowserScheme, IdentityConstants.ApplicationScheme,
                     IdentityConstants.TwoFactorUserIdScheme })
        {
            var cookie = options.Get(scheme);
            Assert.False(cookie.SlidingExpiration);
            Assert.Equal(CookieSecurePolicy.Always, cookie.Cookie.SecurePolicy);
            Assert.Null(cookie.Cookie.Domain);
            Assert.Equal("/", cookie.Cookie.Path);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(string? publicOrigin) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Foundation:Issuer", "https://localhost:7443/");
            if (publicOrigin is not null) builder.UseSetting("Foundation:PublicOrigin", publicOrigin);
            builder.UseSetting("Foundation:BffSecret", new string('x', 40));
            builder.UseSetting("ConnectionStrings:Foundation", "Host=127.0.0.1;Port=1;Database=unconfigured");
            builder.ConfigureServices(services => services.PostConfigure<OpenIdConnectOptions>(
                FoundationIdentitySettings.OidcScheme, options => options.ConfigurationManager =
                    new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
                    {
                        Issuer = "https://localhost:7443/",
                        AuthorizationEndpoint = "https://localhost:7443/connect/authorize",
                        TokenEndpoint = "https://localhost:7443/connect/token"
                    })));
        });
}
