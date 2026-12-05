using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Modules.Saas.RestaurantManagement;

internal static class RestaurantValidation
{
    private static readonly HashSet<string> Permissions = new(StringComparer.Ordinal)
    {
        "restaurant.branches.profile.read",
        "restaurant.branches.profile.write",
        "menu.branches.read",
        "menu.branches.write"
    };

    internal static string RequiredText(string? value, int maximum, string field) =>
        OptionalText(value, maximum, field) ?? throw Invalid(field, "Enter a value.");

    internal static string? OptionalText(string? value, int maximum, string field)
    {
        var cleaned = value?.Trim();
        if (cleaned?.Length > maximum || cleaned?.Contains('\0') == true)
        {
            throw Invalid(field, $"Use at most {maximum} characters and remove invalid characters.");
        }

        return string.IsNullOrEmpty(cleaned) ? null : cleaned;
    }

    internal static string? Email(string? value, string field)
    {
        var cleaned = OptionalText(value, 254, field);
        if (cleaned is not null &&
            (!MailAddress.TryCreate(cleaned, out var parsed) || !string.Equals(cleaned, parsed.Address, StringComparison.Ordinal)))
        {
            throw Invalid(field, "Enter a valid email address.");
        }

        return cleaned;
    }

    internal static long Version(long? version) => version is >= 0
        ? version.Value
        : throw Invalid("Version", "Reload the record and submit its current version.");

    internal static bool IsMenuPermission(string permission) =>
        permission is "menu.branches.read" or "menu.branches.write";

    internal static string[] RolePermissions(string[] permissions, bool includeMenuPermissions)
    {
        if (permissions.Length > Permissions.Count || !Permissions.IsSupersetOf(permissions) ||
            (!includeMenuPermissions && permissions.Any(IsMenuPermission)) ||
            permissions.Distinct(StringComparer.Ordinal).Count() != permissions.Length)
        {
            throw Invalid("Permissions", "Choose valid, distinct permissions for the role.");
        }

        return permissions;
    }

    internal static Guid[] Branches(Guid[] branches)
    {
        if (branches.Length > 100 || branches.Contains(Guid.Empty) || branches.Distinct().Count() != branches.Length)
        {
            throw Invalid("Branches", "Select up to 100 distinct branches.");
        }

        return branches;
    }

    internal static RestaurantBranding Branding(RestaurantBranding input) => new(
        Url(input.LogoUrl, "Logo URL"), Color(input.PrimaryColor, "Primary color"),
        Color(input.SecondaryColor, "Secondary color"), Url(input.BannerUrl, "Banner URL"),
        Email(input.ContactEmail, "Branding contact email"), OptionalText(input.ContactPhone, 50, "Branding contact phone"),
        Url(input.WebsiteUrl, "Website URL"), Url(input.FacebookUrl, "Facebook URL"), Url(input.InstagramUrl, "Instagram URL"),
        OptionalText(input.WelcomeMessage, 500, "Welcome message"), OptionalText(input.ThanksMessage, 500, "Thanks message"),
        Language(input.Language));

    internal static string TokenHash(string token)
    {
        if (token.Length != 64 || !token.All(Uri.IsHexDigit))
        {
            throw Invalid("Invitation code", "Enter the 64-character code from your invitation email.");
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token.ToLowerInvariant())));
    }

    private static string? Url(string? value, string field)
    {
        var cleaned = OptionalText(value, 2048, field);
        if (cleaned is not null &&
            (!Uri.TryCreate(cleaned, UriKind.Absolute, out var uri) ||
             uri.Scheme is not ("https" or "http") || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)))
        {
            throw Invalid(field, "Enter an absolute HTTPS or HTTP URL without credentials.");
        }

        return cleaned;
    }

    private static string? Color(string? value, string field)
    {
        var cleaned = OptionalText(value, 7, field);
        if (cleaned is not null && (cleaned.Length != 7 || cleaned[0] != '#' || !cleaned[1..].All(Uri.IsHexDigit)))
        {
            throw Invalid(field, "Use a six-digit hexadecimal color such as #123ABC.");
        }

        return cleaned;
    }

    private static string? Language(string? value) => value?.Trim() switch
    {
        null or "" => null,
        "en" or "ml" or "hi" => value.Trim(),
        _ => throw Invalid("Language", "Choose English, Malayalam, or Hindi.")
    };

    private static SaasProblem Invalid(string field, string detail) => new(400, $"{field} is invalid", detail);
}
