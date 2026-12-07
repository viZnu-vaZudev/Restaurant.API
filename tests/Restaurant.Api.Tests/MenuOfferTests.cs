using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Saas.MenuManagement;

namespace Restaurant.Api.Tests;

public sealed class MenuOfferTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("fixed", 20, 80)]
    [InlineData("fixed", 120, 0)]
    [InlineData("percentage", 25, 75)]
    [InlineData("percentage", 100, 0)]
    public void Offers_discount_and_clamp_prices(string kind, decimal value, decimal expected)
    {
        var offer = new MenuOffer(kind, value, Start, Start.AddDays(1));
        MenuOffers.Validate(offer);
        Assert.Equal(expected, MenuOffers.Discount(100, offer));
    }

    [Fact]
    public void Offers_use_inclusive_start_exclusive_end_and_round_inr()
    {
        var offer = new MenuOffer("percentage", 12.5m, Start, Start.AddDays(1));
        Assert.Null(MenuOffers.Active(offer, Start.AddTicks(-1)));
        Assert.Same(offer, MenuOffers.Active(offer, Start));
        Assert.Null(MenuOffers.Active(offer, offer.EndsAt));
        Assert.Equal(0.88m, MenuOffers.Discount(1, offer));
        Assert.Equal(123m, MenuOffers.Discount(123, null));
    }

    [Theory]
    [InlineData("fixed", 0)]
    [InlineData("fixed", -1)]
    [InlineData("percentage", 100.01)]
    [InlineData("percentage", 1.001)]
    [InlineData("invalid", 10)]
    public void Invalid_values_are_rejected(string kind, decimal value) =>
        Assert.Throws<SaasProblem>(() => MenuOffers.Validate(new(kind, value, Start, Start.AddDays(1))));

    [Fact]
    public void Invalid_intervals_are_rejected()
    {
        Assert.Throws<SaasProblem>(() => MenuOffers.Validate(new("fixed", 10, Start, Start)));
        Assert.Throws<SaasProblem>(() => MenuOffers.Validate(new("fixed", 10, Start.AddDays(1), Start)));
        Assert.Throws<SaasProblem>(() => MenuOffers.Validate(new("fixed", 10, Start.ToOffset(TimeSpan.FromHours(1)), Start.AddDays(1))));
    }
}
