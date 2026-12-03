namespace Restaurant.Modules.Saas.Application;

/// <summary>Dining integration must supply an existing session fetched and scope-checked on the server.</summary>
public sealed record PersistedDiningSession(Guid TenantId, Guid SessionId, DateTimeOffset StartedAt);

public static class SubscriptionEligibility
{
    public static bool MayStartDining(Subscription? subscription, DateTimeOffset now) =>
        subscription is { Status: "active" or "trialing", StartsAt: { } startsAt, EndsAt: { } endsAt } &&
        startsAt <= now && now < endsAt;

    public static bool MaySettleDining(Guid tenantId, PersistedDiningSession session, DateTimeOffset now) =>
        session.TenantId == tenantId && session.SessionId != Guid.Empty && session.StartedAt <= now;
}
