using Restaurant.Modules.Saas.Application;

namespace Restaurant.Modules.Saas.MenuManagement;

public static class MenuOffers
{
    public static void Validate(MenuOffer? offer)
    {
        if (offer is null) return;
        if (offer.Kind is not ("fixed" or "percentage") || offer.Value <= 0 ||
            offer.Value > (offer.Kind == "percentage" ? 100 : 999_999.99m) ||
            decimal.Round(offer.Value, 2) != offer.Value || offer.StartsAt.Offset != TimeSpan.Zero ||
            offer.EndsAt.Offset != TimeSpan.Zero || offer.StartsAt >= offer.EndsAt)
            throw new SaasProblem(400, "Invalid menu offer", "Use a positive fixed amount or percentage up to 100 and an ordered UTC interval.");
    }

    public static MenuOffer? Active(MenuOffer? offer, DateTimeOffset instant) =>
        offer is not null && offer.StartsAt <= instant && instant < offer.EndsAt ? offer : null;

    public static decimal Discount(decimal price, MenuOffer? offer) => offer is null ? price :
        Math.Max(0, decimal.Round(offer.Kind == "fixed" ? price - offer.Value :
            price * (1 - offer.Value / 100), 2, MidpointRounding.AwayFromZero));
}
