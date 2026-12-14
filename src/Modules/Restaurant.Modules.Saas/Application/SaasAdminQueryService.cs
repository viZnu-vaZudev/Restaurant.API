using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Restaurant.Modules.Saas.Infrastructure;

namespace Restaurant.Modules.Saas.Application;

public sealed record AdminPage<T>(IEnumerable<T> Items, int Page, int PageSize, long Total);
public sealed record AdminListQuery(string? Search = null, string? Status = null, string Sort = "name",
    string Direction = "asc", int Page = 1, int PageSize = 5, Guid? TenantId = null);
public sealed record AdminDashboard(long? TenantCount, long? ActiveSubscriptionCount, long? PendingPaymentCount,
    long VerifiedRevenueMinor, string Currency, bool ExpenseDataAvailable, bool ErrorTelemetryAvailable,
    IEnumerable<MonthlyRevenue> MonthlyRevenue, IEnumerable<SubscriptionStatusCount> SubscriptionStatuses,
    string RevenueDateBasis);
public sealed record MonthlyRevenue(string Month, long VerifiedRevenueMinor);
public sealed record SubscriptionStatusCount(string Status, long Count);
public sealed record RevenueReport(long VerifiedRevenueMinor, long PaymentCount, string Currency,
    DateTimeOffset? From, DateTimeOffset? To);
public sealed record AdminTenant(Guid Id, string Name, Guid? OwnerId, string? SubscriptionStatus, DateTimeOffset CreatedAt);
public sealed record AdminPayment(Guid Id, Guid TenantId, Guid SubscriptionId, string Reference, long AmountMinor,
    string Status, DateTimeOffset RecordedAt);

public sealed class SaasAdminQueryService(SaasTenantService tenants)
{
    public Task<AdminDashboard> Dashboard(ClaimsPrincipal user, CancellationToken ct) =>
        tenants.Run(user, true, null, "saas.platform.read", async data =>
        {
            async Task<long?> Count(string permission, string sql) =>
                await data.Scalar<bool>("SELECT saas.has_permission(@permission)", new { permission })
                    ? await data.Scalar<long>(sql) : null;
            return new AdminDashboard(
                await Count("saas.tenants.read", "SELECT count(*) FROM tenant.tenants"),
                await Count("saas.subscriptions.read", "SELECT count(*) FROM saas.subscriptions WHERE status='active' AND ends_at>now()"),
                await Count("saas.subscriptions.read", "SELECT count(*) FROM saas.payments WHERE status='pending'"),
                await data.Scalar<long>("SELECT COALESCE(sum(amount_minor),0)::bigint FROM saas.payments WHERE status='verified'"),
                "INR", false, false,
                await data.Read<MonthlyRevenue>("""
                    WITH months AS (SELECT generate_series(date_trunc('month',now() AT TIME ZONE 'UTC')-interval '5 months',
                        date_trunc('month',now() AT TIME ZONE 'UTC'),interval '1 month') AS month)
                    SELECT to_char(months.month,'YYYY-MM') AS month,COALESCE(sum(p.amount_minor),0)::bigint AS VerifiedRevenueMinor
                    FROM months LEFT JOIN saas.payments p ON p.status='verified'
                      AND p.recorded_at>=months.month AT TIME ZONE 'UTC'
                      AND p.recorded_at<(months.month+interval '1 month') AT TIME ZONE 'UTC'
                    GROUP BY months.month ORDER BY months.month
                    """),
                await data.Scalar<bool>("SELECT saas.has_permission('saas.subscriptions.read')")
                    ? await data.Read<SubscriptionStatusCount>("""
                        SELECT CASE WHEN status IN ('active','trialing') AND ends_at<=now() THEN 'expired' ELSE status END AS status,
                            count(*) AS count FROM saas.subscriptions GROUP BY 1 ORDER BY 1
                        """) : [],
                "payment recorded_at");
        }, ct);

    public Task<RevenueReport> Revenue(ClaimsPrincipal user, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        if (from >= to) throw new SaasProblem(400, "The report end must follow its start");
        return tenants.Run(user, true, null, "saas.platform.read", async data =>
        {
            const string filter = " FROM saas.payments WHERE status='verified' AND (@from IS NULL OR recorded_at>=@from) AND (@to IS NULL OR recorded_at<@to)";
            var values = new { from = from?.ToUniversalTime(), to = to?.ToUniversalTime() };
            var totals = (await data.Read<RevenueTotals>("SELECT COALESCE(sum(amount_minor),0)::bigint AS revenue, count(*) AS payments" + filter, values)).Single();
            return new RevenueReport(totals.Revenue, totals.Payments, "INR", from, to);
        }, ct);
    }

    private sealed record RevenueTotals(long Revenue, long Payments);

    public async Task<byte[]> ExportRevenue(ClaimsPrincipal user, DateTimeOffset? from, DateTimeOffset? to,
        string format, CancellationToken ct)
    {
        if (format is not ("csv" or "pdf")) throw new SaasProblem(400, "Choose csv or pdf export format");
        var report = await Revenue(user, from, to, ct);
        var lines = new[] { "Verified revenue report", "Currency: INR", "Date basis: payment recorded_at (UTC)",
            "From (inclusive): " + (report.From?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "all time"),
            "To (exclusive): " + (report.To?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "unbounded"),
            "Verified payment count: " + report.PaymentCount.ToString(CultureInfo.InvariantCulture),
            "Verified revenue (minor units): " + report.VerifiedRevenueMinor.ToString(CultureInfo.InvariantCulture) };
        var bytes = format == "csv" ? Encoding.UTF8.GetBytes(
            "currency,verifiedRevenueMinor,paymentCount,fromInclusive,toExclusive,dateBasis\r\n" +
            $"INR,{report.VerifiedRevenueMinor.ToString(CultureInfo.InvariantCulture)},{report.PaymentCount.ToString(CultureInfo.InvariantCulture)},{report.From?.ToUniversalTime():O},{report.To?.ToUniversalTime():O},payment recorded_at UTC\r\n")
            : RevenuePdf(lines);
        await tenants.Run(user, true, null, "saas.platform.read", async data =>
        {
            await data.Audit(SaasAccess.RequireUser(user), null, "report.revenue.export", null,
                new { format, report.From, report.To, report.PaymentCount });
            return true;
        }, ct);
        return bytes;
    }

    private static byte[] RevenuePdf(IEnumerable<string> lines)
    {
        // A single ASCII summary page needs no external renderer or font dependency.
        var content = "BT /F1 12 Tf 50 790 Td 18 TL " + string.Join(" ", lines.Select(line =>
            "(" + line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ") Tj T*")) + " ET";
        var objects = new[] { "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream" };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1)) pdf.Append(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    public Task<AdminPage<AdminTenant>> Tenants(ClaimsPrincipal user, AdminListQuery query, CancellationToken ct, bool export = false) =>
        Page<TenantRow, AdminTenant>(user, query, "saas.tenants.read", """
            SELECT t.id,t.name,t.created_at AS CreatedAt,ownership.user_id AS OwnerId,
              CASE WHEN NOT saas.has_permission('saas.subscriptions.read') THEN NULL ELSE COALESCE((SELECT CASE WHEN s.status IN ('active','trialing') AND s.ends_at<=now() THEN 'expired' ELSE s.status END
              FROM saas.subscriptions s WHERE s.tenant_id=t.id
              ORDER BY (s.status IN ('active','trialing','suspended') AND s.ends_at>now()) DESC NULLS LAST,s.created_at DESC,s.id DESC LIMIT 1),'draft') END AS status
            FROM tenant.tenants t LEFT JOIN saas.tenant_owners ownership ON ownership.tenant_id=t.id
            """, "name", new Dictionary<string, string> { ["name"] = "name", ["status"] = "status", ["createdAt"] = "CreatedAt" },
            row => new AdminTenant(row.Id, row.Name, row.OwnerId, row.Status, row.CreatedAt), ct, export);

    public Task<AdminPage<Plan>> Plans(ClaimsPrincipal user, AdminListQuery query, CancellationToken ct, bool export = false) =>
        Page<PlanRow, Plan>(user, query, "saas.plans.read", """
            SELECT id,name,tier,billing_cycle AS BillingCycle,price_minor AS PriceMinor,trial_days AS TrialDays,
                features::text AS Features,feature_limits::text AS FeatureLimits,active,
                CASE WHEN active THEN 'active' ELSE 'inactive' END AS status FROM saas.plans
            """, "name", new Dictionary<string, string> { ["name"] = "name", ["priceMinor"] = "PriceMinor", ["status"] = "status" },
            row => new Plan(row.Id, row.Name, row.Tier, row.BillingCycle, row.PriceMinor, row.TrialDays,
                JsonSerializer.Deserialize<string[]>(row.Features, SaasData.JsonOptions)!,
                JsonSerializer.Deserialize<Dictionary<string, int>>(row.FeatureLimits, SaasData.JsonOptions)!, row.Active), ct, export);

    public Task<AdminPage<Subscription>> Subscriptions(ClaimsPrincipal user, AdminListQuery query, CancellationToken ct, bool export = false) =>
        Page<Subscription, Subscription>(user, query, "saas.subscriptions.read", """
            SELECT id,tenant_id AS TenantId,plan_id AS PlanId,
              CASE WHEN status IN ('active','trialing') AND ends_at<=now() THEN 'expired' ELSE status END AS status,
              branch_count AS BranchCount,price_minor AS PriceMinor,starts_at AS StartsAt,ends_at AS EndsAt,version
            FROM saas.subscriptions
            """, "CAST(id AS text)", new Dictionary<string, string> { ["name"] = "id", ["status"] = "status", ["priceMinor"] = "PriceMinor", ["endsAt"] = "EndsAt" }, row => row, ct, export);

    public Task<AdminPage<AdminPayment>> Payments(ClaimsPrincipal user, AdminListQuery query, CancellationToken ct, bool export = false) =>
        Page<AdminPayment, AdminPayment>(user, query, "saas.subscriptions.read", """
            SELECT id,tenant_id AS TenantId,subscription_id AS SubscriptionId,reference,amount_minor AS AmountMinor,status,
              recorded_at AS RecordedAt FROM saas.payments
            """, "reference", new Dictionary<string, string> { ["name"] = "reference", ["status"] = "status", ["amountMinor"] = "AmountMinor", ["recordedAt"] = "RecordedAt" }, row => row, ct, export);

    private Task<AdminPage<TResult>> Page<TRow, TResult>(ClaimsPrincipal user, AdminListQuery query, string permission,
        string select, string searchColumn, Dictionary<string, string> sorts, Func<TRow, TResult> map, CancellationToken ct, bool export)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100 || query.Page > 1000000 ||
            query.Search?.Length > 200 || query.Status?.Length > 64 ||
            typeof(TRow) == typeof(PlanRow) && query.TenantId is not null ||
            query.Sort is null || !sorts.TryGetValue(query.Sort, out var sort) || query.Direction is not ("asc" or "desc"))
            throw new SaasProblem(400, "Invalid list query");
        return tenants.Run(user, true, query.TenantId, permission, async data =>
        {
            var filter = " WHERE (@search IS NULL OR " + searchColumn + " ILIKE @search ESCAPE '~') AND (@status IS NULL OR status=@status)";
            // Tenant scope is independently enforced by RLS; this predicate also makes the requested list explicit.
            if (query.TenantId is not null && typeof(TRow) != typeof(TenantRow) && typeof(TRow) != typeof(PlanRow))
                filter += " AND TenantId=@TenantId";
            var values = new
            {
                search = string.IsNullOrWhiteSpace(query.Search) ? null : "%" + query.Search.Trim().Replace("~", "~~").Replace("%", "~%").Replace("_", "~_") + "%",
                status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status,
                query.TenantId,
                limit = query.PageSize,
                offset = (query.Page - 1) * query.PageSize
            };
            var source = " FROM (" + select + ") records";
            if (export)
            {
                var matching = (await data.Read<TRow>("SELECT *" + source + filter + " ORDER BY " + sort + " " + query.Direction + ",id LIMIT 10001", values)).ToArray();
                if (matching.Length > 10000)
                    throw new SaasProblem(422, "Export exceeds 10000 records", "Narrow the filters before exporting. No partial export was created.");
                await data.Audit(SaasAccess.RequireUser(user), query.TenantId, "list.export", null,
                    new { resource = typeof(TResult).Name, count = matching.Length, query.Status, query.Sort, query.Direction });
                return new AdminPage<TResult>(matching.Select(map).ToArray(), 1, matching.Length, matching.LongLength);
            }
            var total = await data.Scalar<long>("SELECT count(*)" + source + filter, values);
            var rows = await data.Read<TRow>("SELECT *" + source + filter + " ORDER BY " + sort + " " + query.Direction + ",id LIMIT @limit OFFSET @offset", values);
            return new AdminPage<TResult>(rows.Select(map).ToArray(), query.Page, query.PageSize, total);
        }, ct);
    }

    private sealed record TenantRow(Guid Id, string Name, DateTimeOffset CreatedAt, Guid? OwnerId, string? Status);
    private sealed record PlanRow(Guid Id, string Name, string Tier, string BillingCycle, long PriceMinor, int TrialDays,
        string Features, string FeatureLimits, bool Active, string Status);
}
