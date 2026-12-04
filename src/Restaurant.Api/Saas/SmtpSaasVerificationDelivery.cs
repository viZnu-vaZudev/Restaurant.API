using System.Globalization;
using System.Net;
using System.Net.Mail;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Saas;

/// <summary>Delivers verification and invitation codes through a configured TLS SMTP relay.</summary>
public sealed class SmtpSaasVerificationDelivery(IConfiguration configuration) : ISaasVerificationDelivery
{
    private readonly SmtpSettings? settings = ReadSettings(configuration.GetSection("Saas:Smtp"));

    public bool IsAvailable => settings is not null;

    public async Task Deliver(string email, string token, string purpose, CancellationToken cancellation)
    {
        var relay = settings ?? throw new InvalidOperationException("SaaS verification delivery is not configured.");
        var subject = purpose switch
        {
            "signup" => "Verify your Restaurant owner account",
            "invitation" => "Accept your Restaurant owner invitation",
            "staff-invitation" => "Accept your Restaurant staff invitation",
            _ => throw new ArgumentException("Unknown verification purpose.", nameof(purpose))
        };

        using var message = new MailMessage(relay.From, new MailAddress(email))
        {
            Subject = subject,
            Body = $"Enter this code in Restaurant Portal to continue: {token}\n\n" +
                "If you did not request this code, you can disregard this message."
        };
        using var client = new SmtpClient(relay.Host, relay.Port)
        {
            EnableSsl = true,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = relay.Credentials
        };
        await client.SendMailAsync(message, cancellation);
    }

    private static SmtpSettings? ReadSettings(IConfiguration section)
    {
        var host = section["Host"]?.Trim();
        var portText = section["Port"] ?? "587";
        var username = section["Username"];
        var password = section["Password"];
        if (string.IsNullOrWhiteSpace(host) || Uri.CheckHostName(host) == UriHostNameType.Unknown ||
            !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535 ||
            !MailAddress.TryCreate(section["From"], out var from) ||
            string.IsNullOrWhiteSpace(username) != string.IsNullOrEmpty(password))
        {
            return null;
        }

        var credentials = string.IsNullOrWhiteSpace(username) ? null : new NetworkCredential(username, password);
        return new SmtpSettings(host, port, from, credentials);
    }

    private sealed record SmtpSettings(string Host, int Port, MailAddress From, NetworkCredential? Credentials);
}
