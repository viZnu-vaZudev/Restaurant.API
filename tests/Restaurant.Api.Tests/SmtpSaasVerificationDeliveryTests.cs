using Microsoft.Extensions.Configuration;
using Restaurant.Api.Saas;

namespace Restaurant.Api.Tests;

public sealed class SmtpSaasVerificationDeliveryTests
{
    [Theory]
    [InlineData(null, null, null, false)]
    [InlineData("0", null, null, false)]
    [InlineData("587", "fixture-user", null, false)]
    [InlineData("587", null, "fixture-password", false)]
    [InlineData("587", "fixture-user", "fixture-password", true)]
    public void Configured_relay_requires_valid_port_and_paired_credentials(
        string? port, string? username, string? password, bool available)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Saas:Smtp:Host"] = port is null ? null : "relay.example.test",
                ["Saas:Smtp:From"] = "owner-verification@example.test",
                ["Saas:Smtp:Port"] = port,
                ["Saas:Smtp:Username"] = username,
                ["Saas:Smtp:Password"] = password
            })
            .Build();

        Assert.Equal(available, new SmtpSaasVerificationDelivery(configuration).IsAvailable);
    }

    [Fact]
    public void Authless_relay_uses_default_starttls_port()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Saas:Smtp:Host"] = "relay.example.test",
                ["Saas:Smtp:From"] = "owner-verification@example.test"
            })
            .Build();

        Assert.True(new SmtpSaasVerificationDelivery(configuration).IsAvailable);
    }
}
