using Restaurant.Modules.Saas.Application;

namespace Restaurant.Modules.Saas.MenuManagement;

internal static class MenuValidation
{
    public static string Name(string? value) => Text(value, 128, "Name");

    public static int Order(int value) => value is >= 0 and <= 1_000_000
        ? value : throw Invalid("Sort order must be between 0 and 1000000.");

    public static long Version(long value) => value >= 0
        ? value : throw Invalid("Version must be nonnegative.");

    public static decimal Price(decimal value)
    {
        ValidateAmount(value, 0);
        return value;
    }

    public static int Minutes(int value) => value is >= 0 and <= 1440
        ? value : throw Invalid("Preparation time must be between 0 and 1440 minutes.");

    public static MenuDetails Details(MenuDetails? details)
    {
        if (details is null || details.Description is { } description && (description.Length > 2000 || description.Contains('\0')))
        {
            throw Invalid("Item details are required and descriptions are limited to 2000 characters.");
        }

        var images = Entries(details.Images, "Images", 10, 1000);
        if (images.Any(image => !Uri.TryCreate(image, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(url.Host) || url.UserInfo.Length > 0))
        {
            throw Invalid("Images must be HTTPS URLs without embedded credentials.");
        }

        return details with
        {
            Description = details.Description?.Trim(),
            Images = images,
            Ingredients = Entries(details.Ingredients, "Ingredients"),
            Allergens = details.Allergens is null ? null : Entries(details.Allergens, "Allergens"),
            DietLabels = Entries(details.DietLabels, "Diet labels"),
            Variants = Options(details.Variants, "Variants"),
            Portions = Options(details.Portions, "Portions"),
            AddOns = Options(details.AddOns, "Add-ons"),
            SpiceOptions = Entries(details.SpiceOptions, "Spice options")
        };
    }

    private static string[] Entries(string[]? entries, string field, int count = 30, int length = 128)
    {
        if (entries is null || entries.Length > count)
        {
            throw Invalid($"{field} must contain at most {count} entries.");
        }

        return entries.Select(entry => Text(entry, length, field)).ToArray();
    }

    private static MenuOption[] Options(MenuOption[]? options, string field)
    {
        if (options is null || options.Length > 30 || options.Any(option => option is null))
        {
            throw Invalid($"{field} must contain at most 30 valid entries.");
        }

        return options.Select(option =>
        {
            ValidateAmount(option.PriceAdjustment, -999_999.99m);
            return option with { Name = Text(option.Name, 128, field) };
        }).ToArray();
    }

    private static string Text(string? value, int length, string field)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > length || text.Any(char.IsControl))
        {
            throw Invalid($"{field} must contain between 1 and {length} characters.");
        }

        return text;
    }

    private static void ValidateAmount(decimal value, decimal minimum)
    {
        if (value < minimum || value > 999_999.99m || decimal.Round(value, 2) != value)
        {
            throw Invalid("INR amounts must be within the permitted range and use at most two decimal places.");
        }
    }

    private static SaasProblem Invalid(string detail) => new(400, "Invalid menu data", detail);
}
