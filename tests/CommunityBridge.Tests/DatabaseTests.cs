using Microsoft.Data.Sqlite;

namespace CommunityBridge.Tests;

/// <summary>Proves the database itself refuses bad data, even if the code above it has a bug.</summary>
[TestFixture]
public class DatabaseTests : DatabaseTestBase
{
    private const int ConstraintViolation = 19; // SQLITE_CONSTRAINT

    [Test] // OPS-02
    public void Reset_CanRunAgain_AndRestoresTheSeedData()
    {
        InsertRequest();

        Db.Reset();

        Assert.That(ScalarSql("SELECT COUNT(*) FROM Nonprofits"), Is.EqualTo(2));
        Assert.That(ScalarSql("SELECT COUNT(*) FROM Staff"), Is.EqualTo(6));
        Assert.That(ScalarSql("SELECT COUNT(*) FROM Participants"), Is.EqualTo(6));
        Assert.That(ScalarSql("SELECT COUNT(*) FROM Funds"), Is.EqualTo(5));
        Assert.That(ScalarSql("SELECT COUNT(*) FROM AssistanceRequests"), Is.Zero);
    }

    [TestCase("CommittedCents = 1000001")]                      // more than the $10,000 allocation
    [TestCase("CommittedCents = 600000, PaidCents = 400001")]   // too much together
    [TestCase("CommittedCents = -1")]
    [TestCase("PaidCents = -1")]
    public void FundTotals_CannotOverspendOrGoNegative(string change) // BR-03
    {
        AssertRefused(() => ExecuteSql($"UPDATE Funds SET {change} WHERE Id = 'f-cb-housing'"));
    }

    [TestCase("f-cb-housing")]
    [TestCase("f-cb-utility")]   // another fund makes no difference
    public void SecondRequest_SamePersonPurposeAndDay_IsRefused(string secondFund) // BR-05, AC-18
    {
        InsertRequest(createdAt: "2026-12-19T00:00:00.0000000Z");

        AssertRefused(() => InsertRequest(fund: secondFund, createdAt: "2026-12-19T23:59:59.0000000Z"));
    }

    [Test] // BR-05: a different person, purpose or day is fine
    public void SecondRequest_ThatDiffers_IsAccepted()
    {
        InsertRequest();

        InsertRequest(participant: "p-cb-002");
        InsertRequest(purpose: "Utilities");
        InsertRequest(createdAt: "2026-12-20T00:00:00.0000000Z");

        Assert.That(ScalarSql("SELECT COUNT(*) FROM AssistanceRequests"), Is.EqualTo(4));
    }

    [Test] // BR-05, AC-19
    public void SecondRequest_AfterARejection_IsAccepted()
    {
        InsertRequest(status: "Rejected");

        InsertRequest();

        Assert.That(ScalarSql("SELECT COUNT(*) FROM AssistanceRequests"), Is.EqualTo(2));
    }

    [Test] // IDEM-01
    public void SecondPayment_ForTheSameRequest_IsRefused()
    {
        InsertRequest(status: "Paid");
        const string payment = """
            INSERT INTO Payments (RequestId, NonprofitId, AmountCents, Reference, PaidBy, PaidAt)
            VALUES (1, 'np-cb', 30000, 'SIM-000001', 'fin-cb-1', '2026-12-19T12:00:00.0000000Z')
            """;
        ExecuteSql(payment);

        AssertRefused(() => ExecuteSql(payment));
    }

    private void InsertRequest(string participant = "p-cb-001", string fund = "f-cb-housing", string purpose = "Rent",
                               string status = "Pending", string createdAt = "2026-12-19T10:00:00.0000000Z") =>
        ExecuteSql($"""
            INSERT INTO AssistanceRequests
                (NonprofitId, ParticipantId, FundId, Purpose, AmountCents, Status, CreatedBy, CreatedAt)
            VALUES ('np-cb', '{participant}', '{fund}', '{purpose}', 30000, '{status}', 'cw-cb-1', '{createdAt}')
            """);

    private static void AssertRefused(Action action)
    {
        var ex = Assert.Throws<SqliteException>(() => action());
        Assert.That(ex!.SqliteErrorCode, Is.EqualTo(ConstraintViolation));
    }
}
