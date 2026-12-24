using Forgebase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Forgebase.Test.Postgres;

/// <summary>
/// Runs only when FORGEBASE_TEST_POSTGRES names a PostgreSQL server the tests may create databases on,
/// for example <c>Host=localhost;Port=5432;Username=postgres;Password=postgres</c>. Never point it at a
/// database you care about: every test creates its own <c>forgebase_test_*</c> database and drops it.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(PostgresDatabase.ServerConnectionString))
            Skip = "Set FORGEBASE_TEST_POSTGRES to run the PostgreSQL tests.";
    }
}

/// <summary>A throwaway database on the FORGEBASE_TEST_POSTGRES server, dropped on dispose.</summary>
internal sealed class PostgresDatabase : IAsyncDisposable
{
    internal static string? ServerConnectionString => Environment.GetEnvironmentVariable("FORGEBASE_TEST_POSTGRES");

    private readonly string _name;

    private PostgresDatabase(string name, string connectionString)
    {
        _name = name;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static async Task<PostgresDatabase> CreateAsync()
    {
        var name = $"forgebase_test_{Guid.NewGuid():N}";
        // template0 is always pristine; template1 may carry local objects or a stale collation version.
        await ExecuteOnServerAsync($"CREATE DATABASE \"{name}\" TEMPLATE template0");
        var connectionString = new NpgsqlConnectionStringBuilder(ServerConnectionString) { Database = name }.ConnectionString;
        return new PostgresDatabase(name, connectionString);
    }

    public ForgebaseDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ForgebaseDbContext>().UseNpgsql(ConnectionString).Options);

    public async ValueTask DisposeAsync()
    {
        await using (var connection = new NpgsqlConnection(ConnectionString)) NpgsqlConnection.ClearPool(connection);
        await ExecuteOnServerAsync($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
    }

    private static async Task ExecuteOnServerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ServerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
