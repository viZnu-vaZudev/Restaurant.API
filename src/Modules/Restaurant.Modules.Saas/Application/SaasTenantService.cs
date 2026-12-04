using System.Security.Claims;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.Application;

public sealed class SaasTenantService(SaasStore store, TimeProvider clock)
{
    public static IReadOnlyList<string> Steps { get; } =
        ["restaurant", "branches", "menu", "tablesQr", "staff", "subscription"];

    public Task<bool> IsTenantOwner(ClaimsPrincipal user, CancellationToken cancellation) =>
        store.Run(SaasAccess.RequireUser(user), null, data =>
            data.Scalar<bool>("SELECT EXISTS (SELECT 1 FROM saas.tenant_owners WHERE user_id=@actor)",
                new { actor = SaasAccess.RequireUser(user) }), cancellation);

    public Task<ItemList<Tenant>> List(ClaimsPrincipal user, bool admin, CancellationToken cancellation) =>
        Run(user, admin, null, "saas.tenants.read", async data =>
        {
            var filter = admin ? "" : " WHERE ownership.user_id = @actor";
            var records = await data.Read<TenantRow>(TenantSelect + filter + " ORDER BY t.name, t.id LIMIT 100",
                new { actor = SaasAccess.RequireUser(user) });
            var tenants = new List<Tenant>();
            foreach (var record in records)
            {
                await data.Execute("SELECT set_config('restaurant.tenant_id', @scope, true)",
                    new { scope = record.Id.ToString("D") });
                tenants.Add(await ReadTenant(data, record.Id));
            }
            return new ItemList<Tenant>(tenants);
        }, cancellation);

    public Task<Tenant> Get(ClaimsPrincipal user, bool admin, Guid tenantId, CancellationToken cancellation) =>
        Run(user, admin, tenantId, "saas.tenants.read",
            data => ReadTenant(data, tenantId), cancellation);

    public Task<Tenant> Create(ClaimsPrincipal user, OwnerTenantInput input, CancellationToken cancellation)
    {
        var ownerId = SaasAccess.RequireUser(user);
        var name = SaasAccess.RequiredText(input.Name);
        var requestId = SaasAccess.RequiredId(input.RequestId);
        return store.Run(ownerId, null, async data =>
        {
            var id = await data.Scalar<Guid>("SELECT saas.create_tenant(@id, @name, @ownerId, @requestId)",
                new { id = Guid.CreateVersion7(), name, ownerId, requestId });
            await data.Execute("SELECT set_config('restaurant.tenant_id', @scope, true)", new { scope = id.ToString("D") });
            return await ReadTenant(data, id);
        }, cancellation);
    }

    public Task<Tenant> Rename(ClaimsPrincipal user, Guid tenantId, NameInput input, CancellationToken cancellation) =>
        Run(user, true, tenantId, "saas.tenants.write", async data =>
        {
            await data.Execute("SELECT saas.rename_tenant(@tenantId, @name)",
                new { tenantId, name = SaasAccess.RequiredText(input.Name) });
            return await ReadTenant(data, tenantId);
        }, cancellation);

    public Task<Tenant> SetStep(ClaimsPrincipal user, Guid tenantId, OnboardingInput input, CancellationToken cancellation) =>
        Run(user, false, tenantId, "", async data =>
        {
            if (!Steps.Contains(input.Step))
            {
                throw new SaasProblem(400, "Unknown onboarding step");
            }

            await data.Execute("""
                INSERT INTO saas.onboarding_steps (tenant_id, step, completed, updated_at)
                VALUES (@tenantId, @Step, @Completed, now())
                ON CONFLICT (tenant_id, step) DO UPDATE SET completed = EXCLUDED.completed, updated_at = now()
                """, new { tenantId, input.Step, input.Completed });
            return await ReadTenant(data, tenantId);
        }, cancellation);

    public Task<ItemList<Branch>> Branches(ClaimsPrincipal user, bool admin, Guid tenantId, CancellationToken cancellation) =>
        Run(user, admin, tenantId, "saas.tenants.read", async data =>
            new ItemList<Branch>(await data.Read<Branch>(
                "SELECT id, name FROM tenant.branches WHERE tenant_id = @tenantId ORDER BY name, id LIMIT 100",
                new { tenantId })), cancellation);

    public Task<Branch> Branch(ClaimsPrincipal user, bool admin, Guid tenantId, Guid? branchId,
        NameInput input, CancellationToken cancellation) =>
        Run(user, admin, tenantId, "saas.tenants.write", async data =>
        {
            var id = branchId ?? Guid.CreateVersion7();
            var name = SaasAccess.RequiredText(input.Name);
            if (branchId is not null)
            {
                await data.Require<Branch>("SELECT id, name FROM tenant.branches WHERE tenant_id = @tenantId AND id = @id",
                    new { tenantId, id });
            }

            await data.Execute("SELECT saas.upsert_branch(@tenantId, @id, @name)", new { tenantId, id, name });
            return new Branch(id, name);
        }, cancellation);

    public Task<Eligibility> ReadEligibility(ClaimsPrincipal user, Guid tenantId, CancellationToken cancellation) =>
        Run(user, false, tenantId, "", async data =>
        {
            var subscription = await data.Find<Subscription>(
                SaasCommercialService.SubscriptionSelect + " WHERE tenant_id = @tenantId" +
                SaasCommercialService.SubscriptionOrder + " LIMIT 1",
                new { tenantId });
            return new Eligibility(SubscriptionEligibility.MayStartDining(subscription, clock.GetUtcNow()));
        }, cancellation);

    public Task<T> Run<T>(ClaimsPrincipal principal, bool admin, Guid? tenantId, string permission,
        Func<SaasData, Task<T>> operation, CancellationToken cancellation)
    {
        var actor = admin ? SaasAccess.RequireAdmin(principal) : SaasAccess.RequireUser(principal);
        return store.Run(actor, tenantId, async data =>
        {
            if (admin)
            {
                await data.RequirePermission(permission);
            }
            else if (tenantId is { } id)
            {
                await data.RequireOwner(id);
            }
            return await operation(data);
        }, cancellation);
    }

    internal static async Task<Tenant> ReadTenant(SaasData data, Guid tenantId) =>
        await BuildTenant(data, await data.Require<TenantRow>(TenantSelect + " WHERE t.id = @tenantId", new { tenantId }));

    private static async Task<Tenant> BuildTenant(SaasData data, TenantRow record)
    {
        var saved = await data.Read<OnboardingStep>(
            "SELECT step, completed FROM saas.onboarding_steps WHERE tenant_id = @Id", new { record.Id });
        var existing = saved.ToDictionary(step => step.Step, StringComparer.Ordinal);
        return new Tenant(record.Id, record.Name, record.Status, record.OwnerId,
            Steps.Select(step => existing.GetValueOrDefault(step) ?? new OnboardingStep(step, false)).ToArray());
    }

    private const string TenantSelect = """
        SELECT t.id, t.name, ownership.user_id AS OwnerId,
               COALESCE((
                 SELECT CASE WHEN s.status IN ('active','trialing') AND s.ends_at <= now() THEN 'expired'
                             ELSE s.status END
                 FROM saas.subscriptions s WHERE s.tenant_id = t.id
                 ORDER BY (s.status IN ('active', 'trialing', 'suspended') AND s.ends_at > now()) DESC NULLS LAST,
                          s.created_at DESC, s.id DESC LIMIT 1
               ), 'draft') AS status
        FROM tenant.tenants t
        LEFT JOIN saas.tenant_owners ownership ON ownership.tenant_id = t.id
        """;

    private sealed record TenantRow(Guid Id, string Name, Guid? OwnerId, string Status);
}
