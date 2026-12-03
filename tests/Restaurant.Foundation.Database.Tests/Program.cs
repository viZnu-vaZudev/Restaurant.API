using Npgsql;

var runtimeConnection = Environment.GetEnvironmentVariable("FOUNDATION_TEST_RUNTIME_CONNECTION");
if (string.IsNullOrWhiteSpace(runtimeConnection))
{
    throw new InvalidOperationException(
        "Set FOUNDATION_TEST_RUNTIME_CONNECTION to the restricted runtime login of the disposable migrated test database.");
}

var connectionString = new NpgsqlConnectionStringBuilder(runtimeConnection)
{
    Pooling = true,
    MinPoolSize = 0,
    MaxPoolSize = 1
};
await using var dataSource = NpgsqlDataSource.Create(connectionString.ConnectionString);

int processId;
await using (var first = await dataSource.OpenConnectionAsync())
{
    await using var runtimeCheck = new NpgsqlCommand("SELECT tenant.runtime_is_isolated()", first);
    if (await runtimeCheck.ExecuteScalarAsync() is not true)
    {
        throw new InvalidOperationException("The pool must authenticate as the restricted runtime login.");
    }

    processId = first.ProcessID;
    await using var transaction = await first.BeginTransactionAsync();
    await AssertEmptyScopeAsync(first, transaction);
    await SetScopeAsync(first, transaction, Guid.NewGuid());
    await transaction.CommitAsync();
}

await using (var second = await dataSource.OpenConnectionAsync())
{
    AssertPoolReused(processId, second);
    await using var transaction = await second.BeginTransactionAsync();
    await AssertEmptyScopeAsync(second, transaction);
    await SetScopeAsync(second, transaction, Guid.NewGuid());
    await transaction.RollbackAsync();
}

await using (var third = await dataSource.OpenConnectionAsync())
{
    AssertPoolReused(processId, third);
    await using var transaction = await third.BeginTransactionAsync();
    await AssertEmptyScopeAsync(third, transaction);
    await transaction.CommitAsync();
}

Console.WriteLine("PostgreSQL transaction-local scope resets after commit and rollback on one reused Npgsql connection.");

static async Task SetScopeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid actorId)
{
    await using var command = new NpgsqlCommand(
        """
        SELECT set_config('restaurant.user_id', @actor, true),
               set_config('restaurant.tenant_id', @tenant, true),
               set_config('restaurant.branch_id', @branch, true)
        """,
        connection,
        transaction);
    command.Parameters.AddWithValue("actor", actorId.ToString("D"));
    command.Parameters.AddWithValue("tenant", Guid.NewGuid().ToString("D"));
    command.Parameters.AddWithValue("branch", Guid.NewGuid().ToString("D"));
    await command.ExecuteNonQueryAsync();

    await using var scope = new NpgsqlCommand(
        """
        SELECT tenant.scope_uuid('restaurant.user_id')
        WHERE tenant.scope_uuid('restaurant.tenant_id') IS NOT NULL
          AND tenant.scope_uuid('restaurant.branch_id') IS NOT NULL
        """,
        connection,
        transaction);
    if (await scope.ExecuteScalarAsync() is not Guid actualActor || actualActor != actorId)
    {
        throw new InvalidOperationException("The transaction-local scope was not set.");
    }
}

static async Task AssertEmptyScopeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
{
    await using var command = new NpgsqlCommand(
        """
        SELECT tenant.scope_uuid('restaurant.user_id') IS NULL
           AND tenant.scope_uuid('restaurant.tenant_id') IS NULL
           AND tenant.scope_uuid('restaurant.branch_id') IS NULL
        """,
        connection,
        transaction);
    if (await command.ExecuteScalarAsync() is not true)
    {
        throw new InvalidOperationException("A previous request's scope survived into the next request.");
    }
}

static void AssertPoolReused(int processId, NpgsqlConnection connection)
{
    if (connection.ProcessID != processId)
    {
        throw new InvalidOperationException("The check did not reuse the original PostgreSQL backend.");
    }
}
