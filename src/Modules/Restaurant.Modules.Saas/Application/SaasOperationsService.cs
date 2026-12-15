using System.Security.Claims;
using System.Text.Json;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.Application;

public sealed class SaasOperationsService(SaasStore store, SaasTenantService tenants, TimeProvider clock)
{
    private const string TicketSelect = """
        SELECT id, tenant_id AS TenantId, title, description, status,
               created_at AS CreatedAt, updated_at AS UpdatedAt FROM saas.support_tickets
        """;
    private const string GrantSelect = """
        SELECT id, actor_id AS ActorId, tenant_id AS TenantId, permission, reason,
               expires_at AS ExpiresAt, revoked_at AS RevokedAt FROM saas.support_grants
        """;
    private const string AnnouncementSelect = "SELECT id, title, message, published FROM saas.announcements";
    private const string ReminderSelect = """
        SELECT id, tenant_id AS TenantId, subscription_id AS SubscriptionId, due_at AS DueAt
        FROM saas.renewal_reminders
        """;

    public Task<ItemList<string>> Permissions(ClaimsPrincipal user, CancellationToken cancellation)
    {
        var actor = SaasAccess.RequireAdmin(user);
        return store.Run(actor, null, async data => new ItemList<string>(await data.Read<string>(
            "SELECT permission FROM saas.admin_permissions WHERE user_id=@actor ORDER BY permission",
            new { actor })), cancellation);
    }

    public Task<bool> SetPermission(ClaimsPrincipal user, PermissionInput input, CancellationToken cancellation) =>
        ManagePermissions(user, async data =>
        {
            ValidatePermissions([input.Permission]);
            var current = await ReadPermissions(data, input.UserId, requireActiveAdministrator: input.Granted);
            var desired = current.Permissions.ToHashSet(StringComparer.Ordinal);
            if (input.Granted) desired.Add(input.Permission); else desired.Remove(input.Permission);
            return await WritePermissions(data, SaasAccess.RequireUser(user), input.UserId, current.Permissions, desired);
        }, cancellation);

    public Task<AdministratorPage> Administrators(ClaimsPrincipal user, string? search, int page, int pageSize,
        CancellationToken cancellation) => Admin(user, ManagePermission, async data =>
        {
            if (page < 1 || pageSize is < 1 or > 100 || page > 1000000 || search?.Length > 256)
                throw new SaasProblem(400, "Invalid administrator search");
            var parameters = new { search = search?.Trim() ?? "", limit = pageSize, offset = (page - 1) * pageSize };
            const string filter = """
                FROM identity.users u WHERE u.is_active AND u.email_confirmed
                AND EXISTS (SELECT 1 FROM identity.user_roles ur JOIN identity.roles r ON r.id=ur.role_id
                            WHERE ur.user_id=u.id AND r.normalized_name='GLOBALADMIN')
                AND (@search='' OR strpos(lower(u.display_name),lower(@search))>0
                     OR strpos(lower(u.email),lower(@search))>0 OR strpos(u.id::text,lower(@search))>0)
                """;
            var total = await data.Scalar<long>("SELECT count(*) " + filter, parameters);
            var items = await data.Read<Administrator>("SELECT u.id,u.display_name AS DisplayName,u.email " + filter +
                " ORDER BY lower(u.display_name),u.id LIMIT @limit OFFSET @offset", parameters);
            return new AdministratorPage(items, page, pageSize, total);
        }, cancellation);

    public Task<ItemList<PermissionDefinition>> PermissionCatalogue(ClaimsPrincipal user, CancellationToken cancellation) =>
        Admin(user, ManagePermission, _ => Task.FromResult(new ItemList<PermissionDefinition>(
            SaasAccess.PermissionNames.Order(StringComparer.Ordinal).Select(name =>
                new PermissionDefinition(name, name.Split('.')[1])))), cancellation);

    public Task<AdministratorPermissions> AdministratorPermissions(ClaimsPrincipal user, Guid userId,
        CancellationToken cancellation) => ManagePermissions(user, data => ReadPermissions(data, userId), cancellation);

    public Task<AdministratorPermissions> ReplacePermissions(ClaimsPrincipal user, Guid userId,
        ReplacePermissionsInput input, CancellationToken cancellation) => ManagePermissions(user, async data =>
        {
            ValidatePermissions(input.Permissions);
            var current = await ReadPermissions(data, userId);
            if (string.IsNullOrWhiteSpace(input.Version) || input.Version != current.Version)
                throw new SaasProblem(409, "Administrator permissions changed", "Reload the latest permissions before saving.");
            await WritePermissions(data, SaasAccess.RequireUser(user), userId, current.Permissions, input.Permissions);
            return await ReadPermissions(data, userId);
        }, cancellation);

    private const string ManagePermission = "saas.admin_permissions.manage";
    private const string ActiveAdministrator = """
        SELECT EXISTS (SELECT 1 FROM identity.users u
        JOIN identity.user_roles ur ON ur.user_id=u.id JOIN identity.roles r ON r.id=ur.role_id
        WHERE u.id=@userId AND u.is_active AND u.email_confirmed AND r.normalized_name='GLOBALADMIN')
        """;

    private Task<T> ManagePermissions<T>(ClaimsPrincipal user, Func<SaasData, Task<T>> action, CancellationToken cancellation) =>
        Admin(user, ManagePermission, async data =>
        {
            // Both write endpoints serialize globally so concurrent removals cannot remove the last manager.
            await data.Execute("SELECT pg_advisory_xact_lock(728419, 1)");
            await data.RequirePermission(ManagePermission);
            return await action(data);
        }, cancellation);

    private static void ValidatePermissions(string[]? permissions)
    {
        if (permissions is null || permissions.Length > SaasAccess.PermissionNames.Count ||
            permissions.Any(permission => permission is null || !SaasAccess.PermissionNames.Contains(permission)) ||
            permissions.Distinct(StringComparer.Ordinal).Count() != permissions.Length)
            throw new SaasProblem(400, "Unknown or duplicate administrator permissions");
    }

    private static async Task<AdministratorPermissions> ReadPermissions(SaasData data, Guid userId, bool requireActiveAdministrator = true)
    {
        SaasAccess.RequiredId(userId);
        if (requireActiveAdministrator && !await data.Scalar<bool>(ActiveAdministrator, new { userId }))
            throw new SaasProblem(404, "Active administrator not found");
        var permissions = (await data.Read<string>(
            "SELECT permission FROM saas.admin_permissions WHERE user_id=@userId ORDER BY permission", new { userId })).ToArray();
        var revision = await data.Scalar<string>("""
            SELECT string_agg(id::text, ',' ORDER BY id) FROM saas.audit_events
            WHERE target_id=@userId AND action='permissions.update'
            """, new { userId });
        var version = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join("\n", permissions) + "\n" + revision)));
        return new AdministratorPermissions(userId, permissions, version);
    }

    private static async Task<bool> WritePermissions(SaasData data, Guid actor, Guid userId,
        IEnumerable<string> current, IEnumerable<string> desired)
    {
        var grants = desired.Except(current, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var revocations = current.Except(desired, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (revocations.Contains(ManagePermission))
        {
            var anotherManager = await data.Scalar<bool>("""
                SELECT EXISTS (SELECT 1 FROM saas.admin_permissions p JOIN identity.users u ON u.id=p.user_id
                WHERE p.permission=@permission AND p.user_id<>@userId AND u.is_active AND u.email_confirmed
                AND u.two_factor_enabled AND (u.lockout_end IS NULL OR u.lockout_end<=statement_timestamp())
                AND EXISTS (SELECT 1 FROM identity.user_roles ur JOIN identity.roles r ON r.id=ur.role_id
                            WHERE ur.user_id=u.id AND r.normalized_name='GLOBALADMIN'))
                """, new { permission = ManagePermission, userId });
            if (!anotherManager) throw new SaasProblem(409, "The last active permission manager cannot be removed");
        }
        // Keep the actor's manage grant until all other writes pass RLS.
        foreach (var permission in grants)
        {
            await data.Execute("INSERT INTO saas.admin_permissions(user_id,permission) VALUES (@userId,@permission)", new { userId, permission });
            await data.Audit(actor, null, "permissions.update", userId, new { permission, granted = true });
        }
        foreach (var permission in revocations.OrderBy(permission => permission == ManagePermission))
        {
            await data.Execute("DELETE FROM saas.admin_permissions WHERE user_id=@userId AND permission=@permission", new { userId, permission });
            await data.Audit(actor, null, "permissions.update", userId, new { permission, granted = false });
        }
        return grants.Length + revocations.Length > 0;
    }

    public Task<Platform> Platform(ClaimsPrincipal user, CancellationToken cancellation) =>
        Admin(user, "saas.platform.read", async data =>
        {
            var revenue = await data.Scalar<long>(
                "SELECT COALESCE(SUM(amount_minor),0)::bigint FROM saas.payments WHERE status='verified'");
            return new Platform(revenue, "INR", "available", ErrorTelemetryAvailable: false);
        }, cancellation);

    public Task<ItemList<Reminder>> Reminders(ClaimsPrincipal user, bool admin, Guid? tenant, CancellationToken cancellation) =>
        tenants.Run(user, admin, tenant, "saas.subscriptions.read", async data =>
            new ItemList<Reminder>(await data.Read<Reminder>(ReminderSelect +
                (tenant is null ? "" : " WHERE tenant_id=@tenant") + " ORDER BY due_at, id LIMIT 100", new { tenant })), cancellation);

    public Task<GeneratedReminders> GenerateReminders(ClaimsPrincipal user, ReminderInput input, CancellationToken cancellation) =>
        Admin(user, "saas.subscriptions.write", async data =>
        {
            var now = clock.GetUtcNow();
            var through = input.Through.ToUniversalTime();
            if (through < now || through > now.AddDays(90))
            {
                throw new SaasProblem(400, "The reminder horizon must be within the coming 90 days");
            }

            var count = await data.Scalar<int>("SELECT saas.generate_reminders(@through)", new { through });
            await data.Audit(SaasAccess.RequireUser(user), null, "reminder.generate", null, new { through, count });
            return new GeneratedReminders(count);
        }, cancellation);

    public Task<ItemList<PlatformSetting>> Settings(ClaimsPrincipal user, CancellationToken cancellation) =>
        Admin(user, "saas.settings.read", async data =>
        {
            var rows = await data.Read<SettingRow>("SELECT key,value::text AS value FROM saas.platform_settings ORDER BY key");
            return new ItemList<PlatformSetting>(rows.Select(row => new PlatformSetting(row.Key, SaasData.ParseJson(row.Value))));
        }, cancellation);

    public Task<PlatformSetting> SaveSetting(ClaimsPrincipal user, string key, SettingInput input, CancellationToken cancellation) =>
        Admin(user, "saas.settings.write", async data =>
        {
            ValidateSetting(key, input.Value);
            var actor = SaasAccess.RequireUser(user);
            await data.Execute("""
                INSERT INTO saas.platform_settings(key,value,updated_by) VALUES (@key,CAST(@value AS jsonb),@actor)
                ON CONFLICT (key) DO UPDATE SET value=EXCLUDED.value,updated_by=EXCLUDED.updated_by,updated_at=now()
                """, new { key, value = input.Value.GetRawText(), actor });
            await data.Audit(actor, null, "setting.update", null, new { key });
            return new PlatformSetting(key, input.Value);
        }, cancellation);

    public Task<ItemList<SupportTicket>> Tickets(ClaimsPrincipal user, bool admin, Guid? tenant, CancellationToken cancellation) =>
        tenants.Run(user, admin, tenant, "saas.support.read", async data =>
            new ItemList<SupportTicket>(await data.Read<SupportTicket>(TicketSelect +
                (tenant is null ? "" : " WHERE tenant_id=@tenant") + " ORDER BY created_at DESC,id DESC LIMIT 100", new { tenant })),
            cancellation);

    public Task<SupportTicket> CreateTicket(ClaimsPrincipal user, bool admin, TicketInput input, CancellationToken cancellation) =>
        tenants.Run(user, admin, SaasAccess.RequiredId(input.TenantId), "saas.support.write", async data =>
        {
            var id = Guid.CreateVersion7();
            await data.Execute("""
                INSERT INTO saas.support_tickets(id,tenant_id,title,description,status)
                VALUES (@id,@TenantId,@title,@description,'open')
                """, new { id, input.TenantId, title = SaasAccess.RequiredText(input.Title),
                    description = SaasAccess.RequiredText(input.Description) });
            await data.Audit(SaasAccess.RequireUser(user), input.TenantId, "support.ticket.create", id);
            return await data.Require<SupportTicket>(TicketSelect + " WHERE id=@id AND tenant_id=@TenantId",
                new { id, input.TenantId });
        }, cancellation);

    public Task<SupportTicket> UpdateTicket(ClaimsPrincipal user, Guid ticketId, TicketUpdateInput input, CancellationToken cancellation) =>
        Admin(user, "saas.support.write", async data =>
        {
            if (input.Status is not ("open" or "pending" or "closed"))
            {
                throw new SaasProblem(400, "Unknown support ticket status");
            }

            var current = await data.Require<SupportTicket>(TicketSelect + " WHERE id=@ticketId FOR UPDATE", new { ticketId });
            await Scope(data, current.TenantId);
            await data.Execute("""
                UPDATE saas.support_tickets SET status=@Status,description=@description,updated_at=now()
                WHERE id=@ticketId AND tenant_id=@TenantId
                """, new { ticketId, current.TenantId, input.Status, description = SaasAccess.RequiredText(input.Description) });
            await data.Audit(SaasAccess.RequireUser(user), current.TenantId, "support.ticket.update", ticketId,
                new { input.Status });
            return await data.Require<SupportTicket>(TicketSelect + " WHERE id=@ticketId AND tenant_id=@TenantId",
                new { ticketId, current.TenantId });
        }, cancellation);

    public Task<ItemList<Announcement>> Announcements(ClaimsPrincipal user, bool admin, Guid? tenant, CancellationToken cancellation) =>
        tenants.Run(user, admin, tenant, "saas.announcements.read", async data =>
            new ItemList<Announcement>(await data.Read<Announcement>(AnnouncementSelect +
                (admin ? "" : " WHERE published") + " ORDER BY created_at DESC,id DESC LIMIT 100")), cancellation);

    public Task<Announcement> SaveAnnouncement(ClaimsPrincipal user, Guid? announcementId, AnnouncementInput input,
        CancellationToken cancellation) =>
        Admin(user, "saas.announcements.write", async data =>
        {
            var id = announcementId ?? Guid.CreateVersion7();
            var values = new { id, title = SaasAccess.RequiredText(input.Title),
                message = SaasAccess.RequiredText(input.Message), input.Published };
            var count = announcementId is null
                ? await data.Execute("""
                    INSERT INTO saas.announcements(id,title,message,published) VALUES(@id,@title,@message,@Published)
                    """, values)
                : await data.Execute("""
                    UPDATE saas.announcements SET title=@title,message=@message,published=@Published,updated_at=now()
                    WHERE id=@id
                    """, values);
            if (count != 1)
            {
                throw new SaasProblem(404, "Announcement not found");
            }
            await data.Audit(SaasAccess.RequireUser(user), null, "announcement.save", id, new { input.Published });
            return await data.Require<Announcement>(AnnouncementSelect + " WHERE id=@id", new { id });
        }, cancellation);

    public Task<ItemList<SupportGrant>> Grants(ClaimsPrincipal user, CancellationToken cancellation)
    {
        var actor = SaasAccess.RequireAdmin(user);
        return store.Run(actor, null, async data =>
        {
            var mayManage = await data.Scalar<bool>("""
                SELECT saas.has_permission('saas.support.read') OR saas.has_permission('saas.support.write')
                """);
            if (!mayManage)
            {
                await data.RequirePermission("saas.support.access");
            }

            var filter = mayManage ? "" : " WHERE actor_id=@actor AND revoked_at IS NULL AND expires_at>now()";
            return new ItemList<SupportGrant>(
                await data.Read<SupportGrant>(GrantSelect + filter + " ORDER BY created_at DESC,id DESC LIMIT 100",
                    new { actor }));
        }, cancellation);
    }

    public Task<SupportGrant> Grant(ClaimsPrincipal user, SupportGrantInput input, CancellationToken cancellation) =>
        tenants.Run(user, true, SaasAccess.RequiredId(input.TenantId), "saas.support.write", async data =>
        {
            var now = clock.GetUtcNow();
            var expiresAt = input.ExpiresAt.ToUniversalTime();
            if (input.Permission is not ("tenant.read" or "onboarding.read" or "subscription.read") ||
                expiresAt <= now || expiresAt > now.AddHours(24) || input.Reason.Length > 400)
            {
                throw new SaasProblem(400, "The support grant must specify a read scope, justification and expiry within 24 hours");
            }
            var id = Guid.CreateVersion7();
            var actor = SaasAccess.RequireUser(user);
            var reason = SaasAccess.RequiredText(input.Reason);
            await data.Execute("""
                INSERT INTO saas.support_grants(id,actor_id,tenant_id,permission,reason,expires_at)
                VALUES (@id,@actor,@TenantId,@Permission,@reason,@expiresAt)
                """, new { id, actor, input.TenantId, input.Permission, reason, expiresAt });
            await data.Audit(actor, input.TenantId, "support.grant", id, new { input.Permission, reason, expiresAt });
            return await data.Require<SupportGrant>(GrantSelect + " WHERE id=@id", new { id });
        }, cancellation);

    public Task<SupportGrant> Revoke(ClaimsPrincipal user, Guid id, ReasonInput input, CancellationToken cancellation) =>
        Admin(user, "saas.support.write", async data =>
        {
            await LockGrant(data, id);
            var current = await data.Require<SupportGrant>(GrantSelect + " WHERE id=@id FOR UPDATE", new { id });
            if (current.RevokedAt is not null)
            {
                return current;
            }
            var reason = SaasAccess.RequiredText(input.Reason);
            await Scope(data, current.TenantId);
            await data.Execute("UPDATE saas.support_grants SET revoked_at=now() WHERE id=@id AND tenant_id=@TenantId",
                new { id, current.TenantId });
            await data.Audit(SaasAccess.RequireUser(user), current.TenantId, "support.revoke", id, new { reason });
            return await data.Require<SupportGrant>(GrantSelect + " WHERE id=@id", new { id });
        }, cancellation);

    public async Task<SupportAccess> Access(ClaimsPrincipal user, Guid id, CancellationToken cancellation)
    {
        var actor = SaasAccess.RequireAdmin(user);
        var result = await Admin(user, "saas.support.access", async data =>
        {
            await LockGrant(data, id);
            var grant = await data.Find<SupportGrant>(GrantSelect + " WHERE id=@id AND actor_id=@actor", new { id, actor });
            if (grant is null || grant.RevokedAt is not null || grant.ExpiresAt <= clock.GetUtcNow())
            {
                await data.Audit(actor, null, "support.access", id, new { }, "denied");
                return null;
            }

            await Scope(data, grant.TenantId);
            if (!await data.Scalar<bool>("SELECT saas.has_support_access(@TenantId,@Permission)",
                    new { grant.TenantId, grant.Permission }))
            {
                await data.Audit(actor, grant.TenantId, "support.access", id, new { grant.Permission }, "denied");
                return null;
            }

            Tenant? tenant = null;
            IEnumerable<Subscription>? subscriptions = null;
            if (grant.Permission == "subscription.read")
            {
                subscriptions = await data.Read<Subscription>(SaasCommercialService.SubscriptionSelect +
                    " WHERE tenant_id=@TenantId ORDER BY created_at DESC,id DESC LIMIT 100", new { grant.TenantId });
            }
            else if (grant.Permission == "tenant.read")
            {
                var info = await data.Require<PublicTenant>("SELECT id,name FROM tenant.tenants WHERE id=@TenantId",
                    new { grant.TenantId });
                tenant = new Tenant(info.Id, info.Name, "", null, []);
            }
            else
            {
                var steps = await data.Read<OnboardingStep>(
                    "SELECT step,completed FROM saas.onboarding_steps WHERE tenant_id=@TenantId ORDER BY step",
                    new { grant.TenantId });
                tenant = new Tenant(grant.TenantId, "", "", null, steps);
            }

            await data.Audit(actor, grant.TenantId, "support.access", id, new { grant.Permission });
            return new SupportAccess(grant.TenantId, grant.Permission, tenant, subscriptions);
        }, cancellation);
        return result ?? throw new SaasProblem(403, "The support grant is unavailable");
    }

    public Task<ItemList<AuditEvent>> Audit(ClaimsPrincipal user, CancellationToken cancellation) =>
        Admin(user, "saas.audit.read", async data =>
        {
            var rows = await data.Read<AuditRow>("""
                SELECT id,actor_id AS ActorId,tenant_id AS TenantId,action,target_id AS TargetId,outcome,
                       occurred_at AS OccurredAt,details::text AS Details FROM saas.audit_events
                ORDER BY occurred_at DESC,id DESC LIMIT 100
                """);
            return new ItemList<AuditEvent>(rows.Select(row => new AuditEvent(row.Id, row.ActorId, row.TenantId,
                row.Action, row.TargetId, row.Outcome, row.OccurredAt, SaasData.ParseJson(row.Details))));
        }, cancellation);

    private Task<T> Admin<T>(ClaimsPrincipal user, string permission, Func<SaasData, Task<T>> operation, CancellationToken cancellation) =>
        tenants.Run(user, true, null, permission, operation, cancellation);

    private static Task LockGrant(SaasData data, Guid id) =>
        data.Execute("SELECT pg_advisory_xact_lock(hashtextextended(CAST(@id AS text), 72005))", new { id });

    private static Task Scope(SaasData data, Guid tenantId) =>
        data.Execute("SELECT set_config('restaurant.tenant_id',@scope,true)", new { scope = tenantId.ToString("D") });

    private static void ValidateSetting(string key, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || value.GetRawText().Length > 8000)
        {
            throw new SaasProblem(400, "Invalid platform setting");
        }

        bool ValidKeys(JsonElement source, Func<JsonElement, bool> valid) =>
            source.EnumerateObject().Count() <= 100 && source.EnumerateObject()
                .All(item => !string.IsNullOrWhiteSpace(item.Name) && item.Name.Length <= 128 && valid(item.Value));

        var okay = key switch
        {
            "feature-flags" => ValidKeys(value, element => element.ValueKind is JsonValueKind.True or JsonValueKind.False),
            "ai" => value.EnumerateObject().Count() == 2 &&
                value.TryGetProperty("provider", out var provider) &&
                (provider.ValueKind == JsonValueKind.Null || provider.ValueKind == JsonValueKind.String &&
                    provider.GetString() is { Length: > 0 and <= 80 }) &&
                value.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Object &&
                ValidKeys(limits, count => count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var number) && number >= 0),
            _ => false
        };
        if (!okay)
        {
            throw new SaasProblem(400, "Unknown or invalid platform setting");
        }
    }

    private sealed record PublicTenant(Guid Id, string Name);
    private sealed record SettingRow(string Key, string Value);
    private sealed record AuditRow(Guid Id, Guid ActorId, Guid? TenantId, string Action, Guid? TargetId,
        string Outcome, DateTimeOffset OccurredAt, string Details);
}
