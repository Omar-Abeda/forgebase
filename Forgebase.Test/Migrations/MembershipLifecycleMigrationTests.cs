using Forgebase.Infrastructure.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace Forgebase.Test.Migrations;

public class MembershipLifecycleMigrationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PermissionInsert_PreservesSeededRowsAndGrants_AndAddsMissingRows(int seeded)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        async Task Execute(string sql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        await Execute("""
            CREATE TABLE permission (
                Id TEXT PRIMARY KEY, CreatedAt TEXT NOT NULL, Description TEXT NOT NULL,
                IsDeleted INTEGER NOT NULL, Name TEXT NOT NULL UNIQUE, UpdatedAt TEXT NOT NULL);
            CREATE TABLE grants (PermissionId TEXT REFERENCES permission(Id));
            """);
        string[] names = ["members.role.change", "members.deactivate", "members.reactivate", "members.remove"];
        for (var i = 0; i < seeded; i++)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO permission VALUES ($id, 'original-date', 'existing description', 0, $name, 'original-date');
                INSERT INTO grants VALUES ($id);
                """;
            command.Parameters.AddWithValue("$id", $"90000000-0000-0000-0000-{i + 8:D12}");
            command.Parameters.AddWithValue("$name", names[i]);
            await command.ExecuteNonQueryAsync();
        }

        // Exercise the migration's actual insert, including a repeat after all rows exist.
        var sql = Assert.Single(new MembershipLifecycle().UpOperations.OfType<SqlOperation>()).Sql;
        await Execute(sql);
        await Execute(sql);
        await using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM permission";
        Assert.Equal(4L, await check.ExecuteScalarAsync());
        check.CommandText = "SELECT COUNT(*) FROM permission WHERE Description = 'existing description'";
        Assert.Equal((long)seeded, await check.ExecuteScalarAsync());
        check.CommandText = "SELECT COUNT(*) FROM grants";
        Assert.Equal((long)seeded, await check.ExecuteScalarAsync());
    }
}
