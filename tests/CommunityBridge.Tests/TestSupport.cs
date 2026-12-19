using CommunityBridge.Core;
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

    /// <summary>Inserts a request row directly, bypassing the business rules.</summary>
    protected void InsertRequest(string participant = "p-cb-001", string fund = "f-cb-housing", string purpose = "Rent",
                                 string status = "Pending", string createdAt = "2026-12-19T10:00:00.0000000Z") =>
        ExecuteSql($"""
            INSERT INTO AssistanceRequests
                (NonprofitId, ParticipantId, FundId, Purpose, AmountCents, Status, CreatedBy, CreatedAt)
            VALUES ('np-cb', '{participant}', '{fund}', '{purpose}', 30000, '{status}', 'cw-cb-1', '{createdAt}')
            """);
}

/// <summary>Adds helpers for testing the business rules as a given staff member.</summary>
public abstract class ServiceTestBase : DatabaseTestBase
{
    /// <summary>Tests control the time, so "today" never changes in the middle of a test.</summary>
    protected TestClock Clock = null!;

    [SetUp]
    public void ResetClock() => Clock = new TestClock();

    /// <summary>The service as seen by one fixture identity.</summary>
    protected AssistanceService As(string? staffId) => new(Db, staffId, Clock);

    protected long CreatePending(string amount = "300.00", string participant = "p-cb-001", string fund = "f-cb-housing") =>
        As("cw-cb-1").CreateRequest(new CreateRequestInput(participant, fund, "Rent", amount)).Request.Id;

    protected long CreateApproved(string amount = "300.00")
    {
        var id = CreatePending(amount);
        As("pm-cb-1").Approve(id);
        return id;
    }

    protected FundSummary Fund(string fundId = "f-cb-housing") => As("fin-cb-1").GetFundingSummaries(fundId).Single();

    protected RequestView Request(long id) => As("fin-cb-1").GetRequest(id);

    protected static void AssertFails(string expectedCode, Action action)
    {
        var ex = Assert.Throws<AppException>(() => action());
        Assert.That(ex!.Code, Is.EqualTo(expectedCode));
    }
}

public sealed class TestClock : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNow;
}
