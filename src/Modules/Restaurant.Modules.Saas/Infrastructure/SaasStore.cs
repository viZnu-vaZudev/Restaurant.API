using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Restaurant.Modules.Saas.Application;
using Restaurant.Modules.Foundation.Infrastructure;

namespace Restaurant.Modules.Saas.Infrastructure;

public sealed class SaasStore(IdentityDbContext database)
{
    // Npgsql exposes PostgreSQL timestamptz as UTC DateTime on the untyped reader API.
    static SaasStore() => SqlMapper.AddTypeHandler(new TimestampHandler());

    private sealed class TimestampHandler : SqlMapper.TypeHandler<DateTimeOffset>
    {
        public override DateTimeOffset Parse(object value) => value switch
        {
            DateTime utc => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)),
            DateTimeOffset timestamp => timestamp,
            _ => throw new DataException("Expected a PostgreSQL timestamp with time zone.")
        };

        public override void SetValue(IDbDataParameter parameter, DateTimeOffset value)
        {
            parameter.DbType = DbType.DateTimeOffset;
            parameter.Value = value.ToUniversalTime();
        }
    }

    public async Task<T> Run<T>(Guid? actor, Guid? tenant, Func<SaasData, Task<T>> operation, CancellationToken cancellation)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellation);
        var data = new SaasData(database.Database.GetDbConnection(), transaction.GetDbTransaction(), cancellation);
        await data.Execute("""
            SELECT set_config('restaurant.user_id', @Actor, true),
                   set_config('restaurant.tenant_id', @Tenant, true)
            """, new { Actor = actor?.ToString("D") ?? "", Tenant = tenant?.ToString("D") ?? "" });
        try
        {
            var result = await operation(data);
            await transaction.CommitAsync(cancellation);
            return result;
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.UniqueViolation
            or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        {
            throw new SaasProblem(409, "The record changed or already exists",
                "Reload the latest record before retrying.");
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.NoDataFound)
        {
            throw new SaasProblem(404, "The related record is unavailable");
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new SaasProblem(403, "Permission denied");
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidParameterValue)
        {
            throw new SaasProblem(400, "The request contains an invalid value");
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.CheckViolation or "P0001")
        {
            throw new SaasProblem(409, "The request violates a record constraint");
        }
    }
}

public sealed class SaasData(DbConnection connection, DbTransaction transaction, CancellationToken cancellation)
{
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web);

    public Task<int> Execute(string sql, object? parameters = null) => connection.ExecuteAsync(Command(sql, parameters));
    public Task<T?> Scalar<T>(string sql, object? parameters = null) => connection.ExecuteScalarAsync<T>(Command(sql, parameters));
    public Task<IEnumerable<T>> Read<T>(string sql, object? parameters = null) => connection.QueryAsync<T>(Command(sql, parameters));
    public Task<T?> Find<T>(string sql, object? parameters = null) => connection.QuerySingleOrDefaultAsync<T>(Command(sql, parameters));
    public async Task<T> Require<T>(string sql, object? parameters = null) where T : class =>
        await Find<T>(sql, parameters) ?? throw new SaasProblem(404, "Record not found");

    public async Task RequirePermission(string permission)
    {
        if (!await Scalar<bool>("SELECT saas.has_permission(@permission)", new { permission }))
        {
            throw new SaasProblem(403, "Permission denied");
        }
    }

    public async Task RequireOwner(Guid tenantId)
    {
        if (!await Scalar<bool>("SELECT saas.is_owner(@tenantId)", new { tenantId }))
        {
            throw new SaasProblem(404, "Tenant not found");
        }
    }

    public Task Audit(Guid actor, Guid? tenant, string action, Guid? target, object? details = null, string outcome = "succeeded") =>
        Execute("""
            INSERT INTO saas.audit_events(id, actor_id, tenant_id, action, target_id, outcome, details)
            VALUES (@id, @actor, @tenant, @action, @target, @outcome, CAST(@details AS jsonb))
            """, new { id = Guid.CreateVersion7(), actor, tenant, action, target, outcome,
                details = JsonSerializer.Serialize(details ?? new { }, JsonOptions) });

    public static JsonElement ParseJson(string value) => JsonSerializer.Deserialize<JsonElement>(value, JsonOptions);

    private CommandDefinition Command(string sql, object? parameters) =>
        new(sql, parameters, transaction, cancellationToken: cancellation);
}
