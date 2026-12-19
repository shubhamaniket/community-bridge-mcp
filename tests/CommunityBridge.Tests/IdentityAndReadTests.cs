using CommunityBridge.Core;

namespace CommunityBridge.Tests;

[TestFixture]
public class IdentityAndReadTests : ServiceTestBase
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("nobody")]
    public void MissingOrUnknownIdentity_IsRejected(string? staffId) // AC-10, SEC-01
    {
        AssertFails(ErrorCodes.Unauthenticated, () => As(staffId).GetCurrentStaff());
        AssertFails(ErrorCodes.Unauthenticated, () => As(staffId).ListParticipants());
        AssertFails(ErrorCodes.Unauthenticated, () => As(staffId).GetFundingSummaries());
        AssertFails(ErrorCodes.Unauthenticated, () => As(staffId).GetRequest(1));
        AssertFails(ErrorCodes.Unauthenticated, () => As(staffId).ListRequests());
    }

    [Test] // SEC-01
    public void Identity_ResolvesToRoleAndNonprofit()
    {
        var staff = As("pm-hh-1").GetCurrentStaff();

        Assert.That(staff.Role, Is.EqualTo("ProgramManager"));
        Assert.That(staff.NonprofitId, Is.EqualTo("np-hh"));
    }

    [Test] // SEC-01: looked up on every call, not remembered from the first one
    public void Identity_IsResolvedOnEveryCall()
    {
        var service = As("cw-cb-1");
        Assert.That(service.GetCurrentStaff().Role, Is.EqualTo("CaseWorker"));

        ExecuteSql("UPDATE Staff SET Role = 'Finance' WHERE Id = 'cw-cb-1'");

        Assert.That(service.GetCurrentStaff().Role, Is.EqualTo("Finance"));
    }

    [TestCase("cw-cb-1")]
    [TestCase("pm-cb-1")]
    [TestCase("fin-cb-1")]
    public void AllRoles_CanRead(string staffId) // SEC-02, FR-01, FR-06
    {
        InsertRequest();
        var me = As(staffId);

        Assert.That(me.ListParticipants(), Has.Count.EqualTo(3));
        Assert.That(me.GetFundingSummaries(), Has.Count.EqualTo(3));
        Assert.That(me.GetRequest(1).Amount, Is.EqualTo("300.00"));
        Assert.That(me.ListRequests(), Has.Count.EqualTo(1));
    }

    [Test] // BR-02
    public void FundingSummary_CalculatesAvailable()
    {
        ExecuteSql("UPDATE Funds SET CommittedCents = 30000, PaidCents = 12550 WHERE Id = 'f-cb-housing'");

        var fund = As("fin-cb-1").GetFundingSummaries("f-cb-housing").Single();

        Assert.That(fund.Allocation, Is.EqualTo("10000.00"));
        Assert.That(fund.Committed, Is.EqualTo("300.00"));
        Assert.That(fund.Paid, Is.EqualTo("125.50"));
        Assert.That(fund.Available, Is.EqualTo("9574.50"));
    }

    [Test] // AC-09, SEC-03: another nonprofit's records do not exist for you
    public void OtherNonprofit_RecordsAreInvisible()
    {
        InsertRequest();
        var outsider = As("cw-hh-1");

        AssertFails(ErrorCodes.NotFound, () => outsider.GetRequest(1));
        AssertFails(ErrorCodes.NotFound, () => outsider.GetFundingSummaries("f-cb-housing"));
        Assert.That(outsider.ListRequests(), Is.Empty);
        AssertFails(ErrorCodes.NotFound, () => outsider.ListRequests(fundId: "f-cb-housing"));
        Assert.That(outsider.ListParticipants().Select(p => p.Id), Has.All.StartWith("p-hh-"));
        Assert.That(outsider.GetFundingSummaries().Select(f => f.FundId), Has.All.StartWith("f-hh-"));
    }

    [Test] // FR-06
    public void ListRequests_FiltersByStatusAndFund()
    {
        InsertRequest(status: "Approved");
        InsertRequest(purpose: "Utilities", fund: "f-cb-utility");
        var me = As("fin-cb-1");

        Assert.That(me.ListRequests(status: "approved").Select(r => r.Id), Is.EqualTo(new long[] { 1 }));
        Assert.That(me.ListRequests(fundId: "f-cb-utility").Select(r => r.Id), Is.EqualTo(new long[] { 2 }));
        Assert.That(me.ListRequests(status: "Paid"), Is.Empty);
        Assert.That(me.ListRequests(fundId: "f-cb-closed"), Is.Empty);   // a real fund with no requests
        AssertFails(ErrorCodes.Validation, () => me.ListRequests(status: "Lost"));
        AssertFails(ErrorCodes.NotFound, () => me.ListRequests(fundId: "f-typo"));
    }

    [Test] // Input is always treated as data, never as SQL
    public void SqlInInput_IsTreatedAsPlainText()
    {
        AssertFails(ErrorCodes.NotFound, () => As("cw-cb-1").GetFundingSummaries("x' OR '1'='1"));
        AssertFails(ErrorCodes.Unauthenticated, () => As("x' OR '1'='1").GetCurrentStaff());
    }
}
