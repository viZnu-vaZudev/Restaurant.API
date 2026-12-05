using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Restaurant.Api.MenuManagement;

namespace Restaurant.Api.Tests;

public sealed class MenuContractTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Versioned_snapshot_matches_menu_routes()
    {
        using var client = factory.CreateClient();
        using var contract = JsonDocument.Parse(await client.GetStringAsync("/openapi/menu-v1.json"));
        var paths = contract.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (path.Name, operation.Name)))
            .Order();
        var controller = typeof(MenuController);
        var prefix = controller.GetCustomAttribute<RouteAttribute>()!.Template;
        var routes = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>())
            .SelectMany(attribute => attribute.HttpMethods.Select(method =>
                (($"/{prefix}/{attribute.Template}").Replace(":guid}", "}", StringComparison.Ordinal),
                    method.ToLowerInvariant())))
            .Order();

        Assert.Equal(routes, paths);
    }

    [Theory]
    [InlineData("catalog")]
    [InlineData("branches")]
    [InlineData("roles")]
    [InlineData("branches/00000000-0000-0000-0000-000000000002/overrides")]
    [InlineData("branches/00000000-0000-0000-0000-000000000002/catalog")]
    public async Task Anonymous_menu_reads_require_sign_in(string resource)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/api/v1/menu/tenants/00000000-0000-0000-0000-000000000001/" + resource);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
