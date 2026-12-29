using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Restaurant.Api.Identity;
using Restaurant.Modules.Foundation.Identity;

namespace Restaurant.Api.Tests;

public sealed class FoundationContractTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("identity_app=globalAdmin", true)]
    [InlineData("identity_app=globalAdmin-light", true)]
    [InlineData("identity_app=globalAdmin-dark", true)]
    [InlineData("identity_app=portal", false)]
    [InlineData("identity_app=unknown", false)]
    [InlineData("identity_app=globalAdmin%22%20onload%3Dalert(1)", false)]
    [InlineData("identity_app=globalAdmin&identity_app=portal", false)]
    [InlineData("test=1", false)]
    public async Task Identity_presentation_hint_is_allowlisted_and_preserved(string query, bool globalAdmin)
    {
        using var client = CreateClient();
        var returnUrl = "/connect/authorize?" + query;
        using var response = await client.GetAsync("/identity/sign-in?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains(globalAdmin ? "class=\"identity-page identity-global-admin" : "class=\"identity-page\"", html);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(returnUrl), html);
        Assert.Contains("name=\"__RequestVerificationToken\"", html);
    }

    [Fact]
    public async Task Missing_database_reports_unavailable_with_matching_correlation()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("/api/v1/foundation/status");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(503, body.GetProperty("status").GetInt32());
        Assert.Equal(response.Headers.GetValues("X-Correlation-ID").Single(),
            body.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task Anonymous_session_contains_no_identity_or_tokens_and_is_not_cacheable()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("authenticated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("displayName").ValueKind);
        Assert.Equal(2, body.EnumerateObject().Count());
    }

    [Theory]
    [InlineData("portal")]
    [InlineData("globalAdmin")]
    public async Task Anonymous_app_access_is_denied(string app)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("/api/v1/session/access?app=" + app);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("/api/v1/session/login?app=https://untrusted.example")]
    [InlineData("/api/v1/session/access?app=unknown")]
    [InlineData("/identity/sign-in?returnUrl=https://untrusted.example")]
    [InlineData("/identity/sign-in?returnUrl=%2F%2Funtrusted.example")]
    [InlineData("/identity/mfa?returnUrl=https://untrusted.example")]
    [InlineData("/identity/mfa?returnUrl=%2Fconnect%2Fauthorize%3Fidentity_app%3DglobalAdmin")]
    [InlineData("/api/v1/session/login?app=globalAdmin&returnUrl=%2Fportal%2F")]
    [InlineData("/api/v1/session/login?app=globalAdmin&returnUrl=%2F%2Funtrusted.example")]
    public async Task Invalid_app_or_return_url_is_rejected_without_redirect(string route)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("/api/v1/session/login?app=portal")]
    [InlineData("/identity/sign-in?returnUrl=%2Fconnect%2Fauthorize%3Ftest%3D1")]
    [InlineData("/api/v1/session/csrf")]
    public async Task Sensitive_routes_reject_http(string route)
    {
        using var client = CreateClient("http");
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Logout_requires_valid_antiforgery_header_and_cookie()
    {
        using var client = CreateClient();
        using var invalid = await client.PostAsync("/api/v1/session/logout", null);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var tokenResponse = await client.GetAsync("/api/v1/session/csrf");
        Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
        var cookie = tokenResponse.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-restaurant-csrf=", cookie);
        Assert.Contains("; secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; httponly", cookie, StringComparison.OrdinalIgnoreCase);
        var token = (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("requestToken").GetString();
        Assert.False(string.IsNullOrEmpty(token));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/session/logout");
        request.Headers.Add("X-CSRF-TOKEN", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var clearedCookies = response.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Contains(clearedCookies, value => value.StartsWith("__Host-restaurant-session=;", StringComparison.Ordinal));
        Assert.Contains(clearedCookies, value => value.StartsWith("__Host-restaurant-identity=;", StringComparison.Ordinal));
        Assert.Contains(clearedCookies, value => value.StartsWith("__Host-restaurant-mfa-challenge=;", StringComparison.Ordinal));
        using var session = await client.GetAsync("/api/v1/session");
        Assert.False((await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Callback_without_protected_state_cannot_create_a_session()
    {
        using var client = CreateClient();
        using var callback = await client.GetAsync("/signin-oidc?code=untrusted&state=untrusted");
        Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        Assert.Null(callback.Headers.Location);
        using var session = await client.GetAsync("/api/v1/session");
        Assert.False((await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authenticated").GetBoolean());
    }

    [Theory]
    [InlineData("sign-in")]
    [InlineData("mfa")]
    public async Task Credential_forms_reject_posts_without_antiforgery(string form)
    {
        using var client = CreateClient();
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["returnUrl"] = "/connect/authorize?client_id=test"
        });
        using var response = await client.PostAsync("/identity/" + form, body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void Issuer_and_bff_cookies_use_revocable_server_side_tickets()
    {
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        Assert.IsType<DatabaseTicketStore>(options.Get(IdentityConstants.ApplicationScheme).SessionStore);
        Assert.IsType<DatabaseTicketStore>(options.Get(FoundationIdentitySettings.BrowserScheme).SessionStore);
        Assert.Null(options.Get(IdentityConstants.TwoFactorUserIdScheme).SessionStore);
    }

    private HttpClient CreateClient(string scheme = "https") => factory.CreateClient(
        new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(scheme + "://localhost"),
            AllowAutoRedirect = false
        });
}
