using CommunityBridge.Core;

namespace CommunityBridge.Tests;

[TestFixture]
public class PaymentTests : ServiceTestBase
{
    private long PaymentCount() => ScalarSql("SELECT COUNT(*) FROM Payments");

    [Test] // AC-02, FR-05, BR-02
    public void Pay_MovesCommittedToPaid_AndAvailableStaysTheSame()
    {
        var id = CreateApproved("300.00");
        Assert.That(Fund().Available, Is.EqualTo("9700.00"));

        var result = As("fin-cb-1").RecordPayment(id);

        Assert.That(result.Request.Status, Is.EqualTo("Paid"));
        Assert.That(result.Payment.Amount, Is.EqualTo("300.00"));
        Assert.That(result.Payment.Reference, Is.EqualTo("SIM-000001"));
        Assert.That(result.Payment.PaidBy, Is.EqualTo("fin-cb-1"));
        Assert.That(result.Fund.Committed, Is.EqualTo("0.00"));
        Assert.That(result.Fund.Paid, Is.EqualTo("300.00"));
        Assert.That(result.Fund.Available, Is.EqualTo("9700.00"));
        Assert.That(Fund(), Is.EqualTo(result.Fund));   // it was really saved
        Assert.That(PaymentCount(), Is.EqualTo(1));
    }

    [Test] // AC-06, IDEM-01
    public void Pay_Twice_PaysOnlyOnce()
    {
        var id = CreateApproved();
        As("fin-cb-1").RecordPayment(id);
        var before = Fund();

        AssertFails(ErrorCodes.AlreadyPaid, () => As("fin-cb-1").RecordPayment(id));

        Assert.That(Fund(), Is.EqualTo(before));
        Assert.That(PaymentCount(), Is.EqualTo(1));
    }

    [TestCase("Pending")]
    [TestCase("Rejected")]
    public void OnlyApprovedRequests_CanBePaid(string status) // AC-07, BR-01
    {
        InsertRequest(status: status);
        var before = Fund();

        AssertFails(ErrorCodes.InvalidTransition, () => As("fin-cb-1").RecordPayment(1));

        Assert.That(Request(1).Status, Is.EqualTo(status));
        Assert.That(Fund(), Is.EqualTo(before));
        Assert.That(PaymentCount(), Is.Zero);
    }

    [Test] // AC-17, BR-04: money promised before the fund closed can still be paid
    public void InactiveFund_CanStillPayApprovedRequests()
    {
        var id = CreateApproved("300.00");
        ExecuteSql("UPDATE Funds SET IsActive = 0 WHERE Id = 'f-cb-housing'");

        var result = As("fin-cb-1").RecordPayment(id);

        Assert.That(result.Request.Status, Is.EqualTo("Paid"));
        Assert.That(result.Fund.Committed, Is.EqualTo("0.00"));
        Assert.That(result.Fund.Paid, Is.EqualTo("300.00"));
    }

    [TestCase("cw-cb-1", ErrorCodes.Forbidden)]   // AC-08: wrong role
    [TestCase("pm-cb-1", ErrorCodes.Forbidden)]
    [TestCase("fin-hh-1", ErrorCodes.NotFound)]   // AC-09: right role, other nonprofit
    public void WrongCaller_ChangesNothing(string staffId, string expectedCode) // SEC-02, SEC-03
    {
        var id = CreateApproved();
        var before = Fund();

        AssertFails(expectedCode, () => As(staffId).RecordPayment(id));

        Assert.That(Request(id).Status, Is.EqualTo("Approved"));
        Assert.That(Fund(), Is.EqualTo(before));
        Assert.That(PaymentCount(), Is.Zero);
    }

    [Test, Repeat(5)] // IDEM-01, CON-01: the same request paid 10 times at the same moment
    public async Task ParallelPayments_PayOnlyOnce()
    {
        var id = CreateApproved("300.00");

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() =>
        {
            try
            {
                As("fin-cb-1").RecordPayment(id);
                return "paid";
            }
            catch (AppException ex)
            {
                return ex.Code;
            }
        })));

        Assert.That(outcomes.Count(o => o == "paid"), Is.EqualTo(1));
        Assert.That(outcomes.Count(o => o == ErrorCodes.AlreadyPaid), Is.EqualTo(9));
        Assert.That(Fund().Paid, Is.EqualTo("300.00"));
        Assert.That(Fund().Available, Is.EqualTo("9700.00"));
        Assert.That(PaymentCount(), Is.EqualTo(1));
    }
}
