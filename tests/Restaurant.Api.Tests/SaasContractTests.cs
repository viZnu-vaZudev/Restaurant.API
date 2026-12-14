using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Restaurant.Api.Saas;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Tests;

public sealed class SaasContractTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Versioned_snapshot_has_every_saas_controller_operation()
    {
        using var client = factory.CreateClient();
        using var contract = JsonDocument.Parse(await client.GetStringAsync("/openapi/saas-v1.json"));
        var operations = contract.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(method => (Path: path.Name, Method: method.Name)))
            .OrderBy(operation => operation);
        var endpoints = typeof(SaasController).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(SaasController)) && !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>())
                .SelectMany(attribute => attribute.HttpMethods.Select(method =>
                    (Path: ("/" + type.GetCustomAttribute<RouteAttribute>()!.Template + "/" + attribute.Template)
                        .TrimEnd('/').Replace(":guid}", "}", StringComparison.Ordinal),
                        Method: method.ToLowerInvariant()))))
            .OrderBy(operation => operation);
        Assert.Equal(endpoints, operations);
    }

    [Fact]
    public async Task Anonymous_owner_and_admin_reads_require_sign_in()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var owner = await client.GetAsync("/api/v1/saas/owner/tenants");
        using var admin = await client.GetAsync("/api/v1/saas/admin/platform");
        Assert.Equal(HttpStatusCode.Unauthorized, owner.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, admin.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/saas/admin/dashboard")]
    [InlineData("/api/v1/saas/admin/tenants/page")]
    [InlineData("/api/v1/saas/admin/plans/page")]
    [InlineData("/api/v1/saas/admin/subscriptions/page")]
    [InlineData("/api/v1/saas/admin/payments/page")]
    [InlineData("/api/v1/saas/admin/tenants/export")]
    [InlineData("/api/v1/saas/admin/plans/export")]
    [InlineData("/api/v1/saas/admin/subscriptions/export")]
    [InlineData("/api/v1/saas/admin/payments/export")]
    [InlineData("/api/v1/saas/admin/reports/revenue")]
    [InlineData("/api/v1/saas/admin/reports/revenue/export")]
    [InlineData("/api/v1/saas/admin/administrators")]
    [InlineData("/api/v1/saas/admin/permissions/catalogue")]
    [InlineData("/api/v1/saas/admin/administrators/11111111-1111-1111-1111-111111111111/permissions")]
    public async Task Global_admin_reads_require_sign_in(string path)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("active", 0, false)]
    [InlineData("active", 1, true)]
    [InlineData("trialing", 1, true)]
    [InlineData("suspended", 1, false)]
    [InlineData("pending", 1, false)]
    public void The_dining_policy_allows_settlement_for_an_existing_scoped_session(
        string status, int hoursRemaining, bool mayStart)
    {
        var tenantId = Guid.NewGuid();
        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        var subscription = new Subscription(Guid.NewGuid(), tenantId, Guid.NewGuid(), status,
            1, 15000, now.AddHours(-1), now.AddHours(hoursRemaining), 1);
        var session = new PersistedDiningSession(tenantId, Guid.NewGuid(), now.AddMinutes(-1));
        Assert.Equal(mayStart, SubscriptionEligibility.MayStartDining(subscription, now));
        Assert.True(SubscriptionEligibility.MaySettleDining(tenantId, session, now));
        Assert.False(SubscriptionEligibility.MaySettleDining(Guid.NewGuid(), session, now));
    }
}
