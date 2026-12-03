using System.Security.Claims;
using System.Text.Json;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.Application;

public sealed class SaasCommercialService(SaasTenantService tenants, SaasStore store, TimeProvider clock)
{
    internal const string SubscriptionSelect = """
        SELECT id, tenant_id AS TenantId, plan_id AS PlanId, status, branch_count AS BranchCount,
               price_minor AS PriceMinor, starts_at AS StartsAt, ends_at AS EndsAt, version FROM saas.subscriptions
        """;
    internal const string SubscriptionOrder = """
         ORDER BY (status IN ('active', 'trialing', 'suspended') AND ends_at > now()) DESC NULLS LAST,
                  created_at DESC, id DESC
        """;
    private const string PaymentSelect = """
        SELECT id, subscription_id AS SubscriptionId, reference, amount_minor AS AmountMinor,
               status, recorded_at AS RecordedAt FROM saas.payments
        """;
    private const string PlanSelect = """
        SELECT id, name, tier, billing_cycle AS BillingCycle, price_minor AS PriceMinor, trial_days AS TrialDays,
               features::text AS Features, feature_limits::text AS FeatureLimits, active FROM saas.plans
        """;

    public Task<ItemList<Plan>> Plans(ClaimsPrincipal user, bool admin, Guid? tenantId, CancellationToken cancellation) =>
        tenants.Run(user, admin, tenantId, admin ? "saas.plans.read" : "", async data =>
        {
            var rows = await data.Read<PlanRow>(PlanSelect + (admin ? "" : " WHERE active") + " ORDER BY name, id LIMIT 100");
            return new ItemList<Plan>(rows.Select(MapPlan).ToArray());
        }, cancellation);

    public Task<Plan> SavePlan(ClaimsPrincipal user, Guid? planId, PlanInput input, CancellationToken cancellation) =>
        tenants.Run(user, true, null, "saas.plans.write", async data =>
        {
            ValidatePlan(input);
            var id = planId ?? Guid.CreateVersion7();
            var values = new
            {
                id, Name = SaasAccess.RequiredText(input.Name), Tier = SaasAccess.RequiredText(input.Tier),
                input.BillingCycle, input.PriceMinor, input.TrialDays, input.Active,
                Features = JsonSerializer.Serialize(input.Features, SaasData.JsonOptions),
                FeatureLimits = JsonSerializer.Serialize(input.FeatureLimits, SaasData.JsonOptions)
            };
            var saved = planId is null
                ? await data.Execute("""
                    INSERT INTO saas.plans(id,name,tier,billing_cycle,price_minor,trial_days,features,feature_limits,active)
                    VALUES (@id,@Name,@Tier,@BillingCycle,@PriceMinor,@TrialDays,CAST(@Features AS jsonb),
                            CAST(@FeatureLimits AS jsonb),@Active)
                    """, values)
                : await data.Execute("""
                    UPDATE saas.plans SET name=@Name,tier=@Tier,billing_cycle=@BillingCycle,price_minor=@PriceMinor,
                      trial_days=@TrialDays,features=CAST(@Features AS jsonb),feature_limits=CAST(@FeatureLimits AS jsonb),
                      active=@Active,updated_at=now(),version=version+1 WHERE id=@id
                    """, values);
            if (saved != 1)
            {
                throw new SaasProblem(404, "Plan not found");
            }
            await data.Audit(SaasAccess.RequireUser(user), null, planId is null ? "plan.create" : "plan.update", id);
            return MapPlan(await data.Require<PlanRow>(PlanSelect + " WHERE id = @id", new { id }));
        }, cancellation);

    public Task<ItemList<Subscription>> Subscriptions(ClaimsPrincipal user, bool admin, Guid tenantId, CancellationToken cancellation) =>
        tenants.Run(user, admin, tenantId, "saas.subscriptions.read", async data =>
        {
            var rows = await data.Read<Subscription>(
                SubscriptionSelect + " WHERE tenant_id = @tenantId" + SubscriptionOrder + " LIMIT 100", new { tenantId });
            return new ItemList<Subscription>(rows.Select(WithCurrentStatus).ToArray());
        }, cancellation);

    public Task<Subscription> Subscribe(ClaimsPrincipal user, Guid tenantId, SubscribeInput input, CancellationToken cancellation) =>
        tenants.Run(user, false, tenantId, "", async data =>
        {
            SaasAccess.RequiredId(input.RequestId);
            SaasAccess.RequiredId(input.PlanId);
            await LockTenant(data, tenantId);
            var previous = await data.Find<Subscription>(
                SubscriptionSelect + " WHERE tenant_id = @tenantId AND request_id = @RequestId", new { tenantId, input.RequestId });
            if (previous is not null)
            {
                if (previous.PlanId != input.PlanId || previous.BranchCount != input.BranchCount)
                {
                    throw new SaasProblem(409, "The request ID is already used for different terms");
                }
                return WithCurrentStatus(previous);
            }

            if (await data.Scalar<bool>("""
                SELECT EXISTS (SELECT 1 FROM saas.subscriptions WHERE tenant_id=@tenantId
                    AND (status='pending' OR (status IN ('active','trialing','suspended') AND ends_at > now())))
                """, new { tenantId }))
            {
                throw new SaasProblem(409, "An existing subscription needs to be managed first");
            }

            var plan = MapPlan(await data.Require<PlanRow>(PlanSelect + " WHERE id=@PlanId AND active", new { input.PlanId }));
            var count = await data.Scalar<int>("SELECT COUNT(*)::integer FROM tenant.branches WHERE tenant_id=@tenantId", new { tenantId });
            if (count < 1 || input.BranchCount != count ||
                plan.FeatureLimits.TryGetValue("branches", out var limit) && count > limit)
            {
                throw new SaasProblem(409, "The quote must match the tenant's configured branches and plan limits");
            }

            var now = clock.GetUtcNow();
            var hasHistory = await data.Scalar<bool>(
                "SELECT EXISTS (SELECT 1 FROM saas.subscriptions WHERE tenant_id=@tenantId)", new { tenantId });
            var trial = plan.TrialDays > 0 && !hasHistory;
            var id = Guid.CreateVersion7();
            await data.Execute("""
                INSERT INTO saas.subscriptions(id,tenant_id,plan_id,status,branch_count,price_minor,billing_cycle,
                  starts_at,ends_at,request_id)
                VALUES (@id,@tenantId,@PlanId,@status,@BranchCount,@price,@BillingCycle,@startsAt,@endsAt,@RequestId)
                """, new
            {
                id, tenantId, input.PlanId, status = trial ? "trialing" : "pending", input.BranchCount,
                price = checked(plan.PriceMinor * input.BranchCount), plan.BillingCycle,
                startsAt = trial ? (DateTimeOffset?)now : null, endsAt = trial ? (DateTimeOffset?)now.AddDays(plan.TrialDays) : null,
                input.RequestId
            });
            await data.Audit(SaasAccess.RequireUser(user), tenantId, "subscription.request", id,
                new { input.PlanId, input.BranchCount, trial });
            return await data.Require<Subscription>(SubscriptionSelect + " WHERE id=@id AND tenant_id=@tenantId", new { id, tenantId });
        }, cancellation);

    public Task<ItemList<Payment>> Payments(ClaimsPrincipal user, bool admin, Guid tenantId, CancellationToken cancellation)
    {
        async Task<ItemList<Payment>> List(SaasData data) => new(await data.Read<Payment>(PaymentSelect +
            " WHERE tenant_id=@tenantId ORDER BY recorded_at DESC, id DESC LIMIT 100", new { tenantId }));

        if (!admin)
        {
            return tenants.Run(user, false, tenantId, "", List, cancellation);
        }

        return store.Run(SaasAccess.RequireAdmin(user), tenantId, async data =>
        {
            if (!await data.Scalar<bool>("SELECT saas.has_permission('saas.subscriptions.read')"))
            {
                await data.RequirePermission("saas.payments.verify");
            }
            return await List(data);
        }, cancellation);
    }

    public Task<Payment> RequestPayment(ClaimsPrincipal user, Guid tenantId, PaymentInput input, CancellationToken cancellation) =>
        tenants.Run(user, false, tenantId, "", async data =>
        {
            SaasAccess.RequiredId(input.RequestId);
            var reference = SaasAccess.RequiredText(input.Reference).ToUpperInvariant();
            await LockTenant(data, tenantId);
            var existing = await data.Find<Payment>(PaymentSelect + " WHERE tenant_id=@tenantId AND request_id=@RequestId",
                new { tenantId, input.RequestId });
            if (existing is not null)
            {
                if (existing.SubscriptionId != input.SubscriptionId || existing.Reference != reference)
                {
                    throw new SaasProblem(409, "The request ID is already used for a different payment");
                }
                return existing;
            }

            var subscription = await data.Require<Subscription>(
                SubscriptionSelect + " WHERE id=@SubscriptionId AND tenant_id=@tenantId", new { tenantId, input.SubscriptionId });
            if (subscription.Status == "suspended")
            {
                throw new SaasProblem(409, "The suspended subscription needs administrator review");
            }
            var id = Guid.CreateVersion7();
            await data.Execute("""
                INSERT INTO saas.payments(id,tenant_id,subscription_id,reference,amount_minor,status,request_id)
                VALUES (@id,@tenantId,@SubscriptionId,@reference,@PriceMinor,'pending',@RequestId)
                """, new { id, tenantId, input.SubscriptionId, reference, subscription.PriceMinor, input.RequestId });
            await data.Audit(SaasAccess.RequireUser(user), tenantId, "payment.request", id);
            return await data.Require<Payment>(PaymentSelect + " WHERE id=@id AND tenant_id=@tenantId", new { id, tenantId });
        }, cancellation);

    public Task<Payment> VerifyPayment(ClaimsPrincipal user, Guid tenantId, Guid paymentId,
        VerifyPaymentInput input, CancellationToken cancellation) =>
        tenants.Run(user, true, tenantId, "saas.payments.verify", async data =>
        {
            var reason = SaasAccess.RequiredText(input.Reason);
            var actor = SaasAccess.RequireUser(user);
            await LockTenant(data, tenantId);
            var payment = await data.Require<Payment>(PaymentSelect + " WHERE tenant_id=@tenantId AND id=@paymentId FOR UPDATE",
                new { tenantId, paymentId });
            var status = input.Approved ? "verified" : "rejected";
            if (payment.Status == status)
            {
                return payment;
            }
            if (payment.Status != "pending")
            {
                throw new SaasProblem(409, "Payment already reviewed");
            }

            await data.Execute("""
                UPDATE saas.payments SET status=@status, verified_at=now(), verified_by=@actor
                WHERE tenant_id=@tenantId AND id=@paymentId AND status='pending'
                """, new { tenantId, paymentId, status, actor });
            await data.Audit(actor, tenantId, "payment.verify", paymentId, new { status, reason });
            return payment with { Status = status };
        }, cancellation);

    public Task<Subscription> Transition(ClaimsPrincipal user, Guid tenantId, Guid subscriptionId, TransitionInput input,
        CancellationToken cancellation) =>
        tenants.Run(user, true, tenantId, "saas.subscriptions.write", async data =>
        {
            var reason = SaasAccess.RequiredText(input.Reason);
            var now = clock.GetUtcNow();
            await LockTenant(data, tenantId);
            var scope = new { tenantId, subscriptionId };
            var subscription = WithCurrentStatus(await data.Require<Subscription>(SubscriptionSelect +
                " WHERE tenant_id=@tenantId AND id=@subscriptionId FOR UPDATE", scope));
            if (subscription.Version != input.Version)
            {
                throw new SaasProblem(409, "The subscription has changed");
            }

            var startsAt = subscription.StartsAt;
            var endsAt = subscription.EndsAt;
            var status = subscription.Status;
            switch (input.Action)
            {
                case "activate" when status is "pending" or "trialing" or "suspended" or "expired":
                case "renew" when status is "active" or "trialing" or "expired":
                    if (status != "pending" && await data.Scalar<bool>("""
                        SELECT EXISTS (SELECT 1 FROM saas.subscriptions
                            WHERE tenant_id=@tenantId AND id<>@subscriptionId AND status='pending')
                        """, scope))
                    {
                        throw new SaasProblem(409, "A newer subscription is awaiting activation");
                    }
                    var branchCount = await data.Scalar<int>(
                        "SELECT saas.subscription_branch_count(@tenantId)", scope);
                    if (branchCount > subscription.BranchCount)
                    {
                        throw new SaasProblem(409, "The subscription quote no longer covers the tenant's branches");
                    }
                    var paymentId = await data.Scalar<Guid?>("""
                        SELECT id FROM saas.payments
                        WHERE tenant_id=@tenantId AND subscription_id=@subscriptionId AND status='verified' AND applied_at IS NULL
                        ORDER BY verified_at, id LIMIT 1 FOR UPDATE
                        """, scope);
                    if (paymentId is null)
                    {
                        throw new SaasProblem(409, "An unused verified payment is required");
                    }
                    var cycle = await data.Scalar<string>(
                        "SELECT billing_cycle FROM saas.subscriptions WHERE tenant_id=@tenantId AND id=@subscriptionId", scope);
                    var renewalStart = input.Action == "renew" && endsAt is { } prior && prior > now ? prior : now;
                    startsAt = input.Action == "renew" && startsAt is { } start && endsAt > now ? start : now;
                    endsAt = cycle == "annual" ? renewalStart.AddYears(1) : renewalStart.AddMonths(1);
                    await data.Execute("""
                        UPDATE saas.subscriptions SET status='expired',version=version+1,updated_at=now()
                        WHERE tenant_id=@tenantId AND id<>@subscriptionId
                          AND status IN ('active','trialing','suspended') AND ends_at<=now()
                        """, scope);
                    status = "active";
                    await data.Execute("UPDATE saas.payments SET applied_at=now() WHERE id=@paymentId AND tenant_id=@tenantId",
                        new { paymentId, tenantId });
                    break;
                case "suspend" when status is "active" or "trialing":
                    status = "suspended";
                    break;
                case "extend" when status is "active" or "trialing":
                    if (input.EndsAt is not { } end || end <= endsAt || end <= now)
                    {
                        throw new SaasProblem(400, "The extension must end after the current subscription");
                    }
                    endsAt = end.ToUniversalTime();
                    break;
                default:
                    throw new SaasProblem(409, "The requested subscription transition is unavailable");
            }

            var written = await data.Execute("""
                UPDATE saas.subscriptions SET status=@status,starts_at=@startsAt,ends_at=@endsAt,
                    version=version+1,updated_at=now()
                WHERE tenant_id=@tenantId AND id=@subscriptionId AND version=@Version
                """, new { tenantId, subscriptionId, status, startsAt, endsAt, input.Version });
            if (written != 1)
            {
                throw new SaasProblem(409, "The subscription has changed");
            }
            await data.Audit(SaasAccess.RequireUser(user), tenantId, "subscription." + input.Action, subscriptionId,
                new { status, reason, endsAt });
            return subscription with { Status = status, StartsAt = startsAt, EndsAt = endsAt, Version = subscription.Version + 1 };
        }, cancellation);

    private Subscription WithCurrentStatus(Subscription subscription) =>
        (subscription.Status is "active" or "trialing") && subscription.EndsAt <= clock.GetUtcNow()
            ? subscription with { Status = "expired" } : subscription;

    internal static Task LockTenant(SaasData data, Guid tenantId) => data.Execute(
        "SELECT pg_advisory_xact_lock(hashtextextended(CAST(@tenantId AS text), 72002))", new { tenantId });

    private static void ValidatePlan(PlanInput input)
    {
        if (input.BillingCycle is not ("monthly" or "annual") ||
            input.Features.Any(feature => string.IsNullOrWhiteSpace(feature) || feature.Length > 128) ||
            input.Features.Distinct(StringComparer.Ordinal).Count() != input.Features.Length ||
            input.FeatureLimits.Count > 100 ||
            input.FeatureLimits.Any(limit => string.IsNullOrWhiteSpace(limit.Key) || limit.Key.Length > 128 || limit.Value < 0))
        {
            throw new SaasProblem(400, "Invalid plan terms");
        }
    }

    private static Plan MapPlan(PlanRow row) => new(row.Id, row.Name, row.Tier, row.BillingCycle, row.PriceMinor, row.TrialDays,
        JsonSerializer.Deserialize<string[]>(row.Features, SaasData.JsonOptions)!,
        JsonSerializer.Deserialize<Dictionary<string, int>>(row.FeatureLimits, SaasData.JsonOptions)!, row.Active);

    private sealed record PlanRow(Guid Id, string Name, string Tier, string BillingCycle, long PriceMinor, int TrialDays,
        string Features, string FeatureLimits, bool Active);
}
