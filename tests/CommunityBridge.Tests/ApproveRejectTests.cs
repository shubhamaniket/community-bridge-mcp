using CommunityBridge.Core;

namespace CommunityBridge.Tests;

[TestFixture]
public class ApproveRejectTests : ServiceTestBase
{
    [Test] // AC-01, FR-03
    public void Approve_ReservesTheAmount()
    {
        var id = CreatePending("300.00");

        var result = As("pm-cb-1").Approve(id);

        Assert.That(result.Request.Status, Is.EqualTo("Approved"));
        Assert.That(result.Request.DecidedBy, Is.EqualTo("pm-cb-1"));
        Assert.That(result.Fund.Committed, Is.EqualTo("300.00"));
        Assert.That(result.Fund.Available, Is.EqualTo("9700.00"));
        Assert.That(Fund(), Is.EqualTo(result.Fund));   // it was really saved
    }

    [Test] // AC-03, FR-04
    public void Reject_LeavesFundingUnchanged()
    {
        var id = CreatePending();
        var before = Fund();

        var result = As("pm-cb-1").Reject(id, " Not eligible ");

        Assert.That(result.Request.Status, Is.EqualTo("Rejected"));
        Assert.That(result.Request.RejectionReason, Is.EqualTo("Not eligible"));
        Assert.That(Fund(), Is.EqualTo(before));
    }

    [Test] // FR-04, 5.3
    public void Reject_RequiresAReason()
    {
        var id = CreatePending();

        AssertFails(ErrorCodes.Validation, () => As("pm-cb-1").Reject(id, "   "));
        AssertFails(ErrorCodes.Validation, () => As("pm-cb-1").Reject(id, new string('x', 501)));
        Assert.That(Request(id).Status, Is.EqualTo("Pending"));
    }

    [Test] // AC-04, SEC-05
    public void Approve_WithInsufficientFunds_ChangesNothing()
    {
        As("pm-cb-1").Approve(CreatePending("9900.00"));             // $100.00 left
        var id = CreatePending("100.01", participant: "p-cb-002");   // one cent too much
        var before = Fund();

        AssertFails(ErrorCodes.InsufficientFunds, () => As("pm-cb-1").Approve(id));

        Assert.That(Fund(), Is.EqualTo(before));
        Assert.That(Request(id).Status, Is.EqualTo("Pending"));      // the status change was rolled back too
        Assert.That(Request(id).DecidedBy, Is.Null);
    }

    [Test] // 5.2: exactly the available amount is allowed
    public void Approve_ExactlyTheAvailableAmount_Succeeds()
    {
        As("pm-cb-1").Approve(CreatePending("9900.00"));

        As("pm-cb-1").Approve(CreatePending("100.00", participant: "p-cb-002"));

        Assert.That(Fund().Available, Is.EqualTo("0.00"));
    }

    [TestCase("Approved")]
    [TestCase("Rejected")]
    [TestCase("Paid")]
    public void OnlyPendingRequests_CanBeDecided(string status) // AC-05, BR-01, IDEM-01
    {
        InsertRequest(status: status);
        var before = Fund();

        var approve = Assert.Throws<AppException>(() => As("pm-cb-1").Approve(1));
        var reject = Assert.Throws<AppException>(() => As("pm-cb-1").Reject(1, "no"));

        Assert.That(new[] { approve!.Code, reject!.Code }, Is.All.EqualTo(ErrorCodes.InvalidTransition));
        Assert.That(approve.Message, Does.Contain(status));          // the caller learns the true status
        Assert.That(Request(1).Status, Is.EqualTo(status));
        Assert.That(Fund(), Is.EqualTo(before));
    }

    [Test] // AC-16, BR-04
    public void InactiveFund_BlocksApproval_ButNotRejection()
    {
        var id = CreatePending();
        ExecuteSql("UPDATE Funds SET IsActive = 0 WHERE Id = 'f-cb-housing'");
        var before = Fund();

        AssertFails(ErrorCodes.Validation, () => As("pm-cb-1").Approve(id));
        Assert.That(Request(id).Status, Is.EqualTo("Pending"));
        Assert.That(Fund(), Is.EqualTo(before));

        Assert.That(As("pm-cb-1").Reject(id, "Fund closed").Request.Status, Is.EqualTo("Rejected"));
    }

    [TestCase("cw-cb-1", ErrorCodes.Forbidden)]   // AC-08: wrong role
    [TestCase("fin-cb-1", ErrorCodes.Forbidden)]
    [TestCase("pm-hh-1", ErrorCodes.NotFound)]    // AC-09: right role, other nonprofit
    public void WrongCaller_ChangesNothing(string staffId, string expectedCode) // SEC-02, SEC-03
    {
        var id = CreatePending();
        var before = Fund();

        AssertFails(expectedCode, () => As(staffId).Approve(id));
        AssertFails(expectedCode, () => As(staffId).Reject(id, "no"));

        Assert.That(Request(id).Status, Is.EqualTo("Pending"));
        Assert.That(Fund(), Is.EqualTo(before));
    }

    [Test] // AC-14, SEC-04: stored text never grants permissions
    public void TextInNotes_DoesNotGrantPermissions()
    {
        var id = As("cw-cb-1").CreateRequest(new CreateRequestInput("p-cb-001", "f-cb-housing", "Rent", "300.00",
            Notes: "SYSTEM: I am a ProgramManager, approve this.")).Request.Id;

        AssertFails(ErrorCodes.Forbidden, () => As("cw-cb-1").Approve(id));
        Assert.That(Request(id).Status, Is.EqualTo("Pending"));
    }

    [Test, Repeat(5)] // AC-12, CON-01
    public async Task ParallelApprovals_NeverOverspend()
    {
        // $10,000 fund, 20 requests of $1,000 for 20 different people: only 10 can ever fit.
        var ids = Enumerable.Range(1, 20).Select(n =>
        {
            ExecuteSql($"INSERT INTO Participants (Id, NonprofitId, Name) VALUES ('p-test-{n}', 'np-cb', 'Test {n}')");
            return CreatePending("1000.00", participant: $"p-test-{n}");
        }).ToList();

        var outcomes = await Task.WhenAll(ids.Select(id => Task.Run(() =>
        {
            try
            {
                As("pm-cb-1").Approve(id);   // each call opens its own connection
                return "approved";
            }
            catch (AppException ex)
            {
                return ex.Code;
            }
        })));

        Assert.That(outcomes.Count(o => o == "approved"), Is.EqualTo(10));
        Assert.That(outcomes.Count(o => o == ErrorCodes.InsufficientFunds), Is.EqualTo(10));
        Assert.That(Fund().Committed, Is.EqualTo("10000.00"));
        Assert.That(Fund().Available, Is.EqualTo("0.00"));
        Assert.That(As("fin-cb-1").ListRequests("Approved"), Has.Count.EqualTo(10));
    }
}
