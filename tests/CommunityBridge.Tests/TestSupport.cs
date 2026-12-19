using CommunityBridge.Core.Data;

namespace CommunityBridge.Tests;

/// <summary>Gives every test its own freshly seeded SQLite file.</summary>
public abstract class DatabaseTestBase
{
    protected Database Db = null!;

    [SetUp]
    public void CreateDatabase()
    {
        Db = new Database(Path.Combine(Path.GetTempPath(), $"cb-test-{Guid.NewGuid():N}.db"));
        Db.Reset();
    }

    [TearDown]
    public void DeleteDatabase()
    {
        foreach (var file in new[] { Db.Path, Db.Path + "-wal", Db.Path + "-shm" })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>Runs SQL directly, bypassing the business rules.</summary>
    protected int ExecuteSql(string sql)
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    protected long ScalarSql(string sql)
    {
        using var connection = Db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }
}
