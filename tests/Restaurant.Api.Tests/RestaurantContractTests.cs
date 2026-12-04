using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Restaurant.Api.RestaurantManagement;

namespace Restaurant.Api.Tests;

public sealed class RestaurantContractTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Versioned_snapshot_matches_the_restaurant_endpoints()
    {
        using var client = factory.CreateClient();
        using var contract = JsonDocument.Parse(await client.GetStringAsync("/openapi/restaurant-v1.json"));
        var operations = contract.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(method => (Path: path.Name, Method: method.Name)))
            .OrderBy(operation => operation);
        var endpoints = typeof(RestaurantController).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(RestaurantController)) && !type.IsAbstract)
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
    public async Task Anonymous_restaurant_reads_require_sign_in()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/api/v1/restaurant/tenants");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/restaurant/invitations/register")]
    [InlineData("/api/v1/restaurant/invitations/register/")]
    public async Task Invitation_registration_requires_an_isolated_database(string path)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await client.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
