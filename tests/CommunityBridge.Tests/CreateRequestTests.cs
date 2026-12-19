using CommunityBridge.Core;

namespace CommunityBridge.Tests;

[TestFixture]
public class CreateRequestTests : ServiceTestBase
{
    private static readonly CreateRequestInput MariaRent = new("p-cb-001", "f-cb-housing", "Rent", "300.00");

    private CreateRequestResult Create(CreateRequestInput input) => As("cw-cb-1").CreateRequest(input);

    private long RequestCount() => ScalarSql("SELECT COUNT(*) FROM AssistanceRequests");

    [Test] // FR-02
    public void Create_StartsPending_AndReservesNothing()
    {
        var before = As("cw-cb-1").GetFundingSummaries();

        var request = Create(MariaRent with { Purpose = "rent", Notes = "  December shortfall  " }).Request;

        Assert.That(request.Status, Is.EqualTo("Pending"));
        Assert.That(request.Purpose, Is.EqualTo("Rent"));
        Assert.That(request.Amount, Is.EqualTo("300.00"));
        Assert.That(request.Notes, Is.EqualTo("December shortfall"));
        Assert.That(request.CreatedBy, Is.EqualTo("cw-cb-1"));
        Assert.That(As("cw-cb-1").GetFundingSummaries(), Is.EqualTo(before));
    }

    [TestCase("pm-cb-1")]
    [TestCase("fin-cb-1")]
    public void OnlyCaseWorkers_CanCreate(string staffId) // AC-08, SEC-02
    {
        AssertFails(ErrorCodes.Forbidden, () => As(staffId).CreateRequest(MariaRent));
        Assert.That(RequestCount(), Is.Zero);
    }

    [TestCase("p-unknown", "f-cb-housing", "Rent", "10.00", ErrorCodes.NotFound)]
    [TestCase("p-cb-001", "f-unknown", "Rent", "10.00", ErrorCodes.NotFound)]
    [TestCase("p-hh-001", "f-cb-housing", "Rent", "10.00", ErrorCodes.NotFound)]     // other nonprofit (AC-09)
    [TestCase("p-cb-001", "f-hh-transit", "Rent", "10.00", ErrorCodes.NotFound)]     // other nonprofit (AC-09)
    [TestCase("p-cb-001", "f-cb-closed", "Rent", "10.00", ErrorCodes.Validation)]    // inactive fund (BR-04)
    [TestCase("p-cb-001", "f-cb-housing", "Holiday", "10.00", ErrorCodes.Validation)]
    [TestCase("", "f-cb-housing", "Rent", "10.00", ErrorCodes.Validation)]
    [TestCase("p-cb-001", " ", "Rent", "10.00", ErrorCodes.Validation)]
    [TestCase("p-cb-001", "f-cb-housing", "Rent", "0", ErrorCodes.Validation)]
    [TestCase("p-cb-001", "f-cb-housing", "Rent", "-5", ErrorCodes.Validation)]
    [TestCase("p-cb-001", "f-cb-housing", "Rent", "10.001", ErrorCodes.Validation)]
    [TestCase("p-cb-001", "f-cb-housing", "Rent", "abc", ErrorCodes.Validation)]
    [TestCase("p-cb-001", "f-cb-housing", "Rent", "10000.01", ErrorCodes.Validation)]
    public void InvalidInput_CreatesNothing(string participant, string fund, string purpose, string amount,
                                            string expectedCode) // AC-11, SEC-05
    {
        AssertFails(expectedCode, () => Create(new CreateRequestInput(participant, fund, purpose, amount)));
        Assert.That(RequestCount(), Is.Zero);
    }

    [Test] // 5.3: 500 characters is allowed, 501 is not
    public void Notes_HaveALengthLimit()
    {
        AssertFails(ErrorCodes.Validation, () => Create(MariaRent with { Notes = new string('x', 501) }));
        Assert.That(Create(MariaRent with { Notes = new string('x', 500) }).Request.Notes, Has.Length.EqualTo(500));
    }

    [TestCase("f-cb-housing")]
    [TestCase("f-cb-utility")]   // another fund makes no difference
    public void SecondRequest_SamePersonPurposeAndDay_IsADuplicate(string secondFund) // AC-18, BR-05
    {
        Create(MariaRent);

        AssertFails(ErrorCodes.DuplicateRequest, () => Create(MariaRent with { FundId = secondFund, Amount = "50.00" }));
        Assert.That(RequestCount(), Is.EqualTo(1));
    }

    [Test] // BR-05: a different person, purpose or day is fine
    public void SecondRequest_ThatDiffers_IsAccepted()
    {
        Create(MariaRent);

        Create(MariaRent with { ParticipantId = "p-cb-002" });
        Create(MariaRent with { Purpose = "Utilities" });
        Clock.UtcNow = Clock.UtcNow.AddDays(1);
        Create(MariaRent);

        Assert.That(RequestCount(), Is.EqualTo(4));
    }

    [Test] // AC-19
    public void SecondRequest_AfterARejection_IsAccepted()
    {
        InsertRequest(status: "Rejected");   // Maria, Rent, same day as the test clock

        Assert.That(Create(MariaRent).Request.Status, Is.EqualTo("Pending"));
    }

    [Test] // AC-13, IDEM-02: a retry is not a duplicate
    public void SameKeyAndDetails_ReturnsTheOriginal()
    {
        var first = Create(MariaRent with { IdempotencyKey = "retry-1" });
        var second = Create(MariaRent with { IdempotencyKey = "retry-1" });

        Assert.That(first.Replayed, Is.False);
        Assert.That(second.Replayed, Is.True);
        Assert.That(second.Request, Is.EqualTo(first.Request));
        Assert.That(RequestCount(), Is.EqualTo(1));
    }

    [Test] // IDEM-02
    public void SameKey_DifferentDetails_IsAConflict()
    {
        Create(MariaRent with { IdempotencyKey = "k" });

        AssertFails(ErrorCodes.IdempotencyConflict, () => Create(MariaRent with { IdempotencyKey = "k", Amount = "999.00" }));
        Assert.That(RequestCount(), Is.EqualTo(1));
    }

    [Test] // IDEM-02, SEC-03: keys are separate for each nonprofit
    public void SameKey_InAnotherNonprofit_IsIndependent()
    {
        Create(MariaRent with { IdempotencyKey = "k" });

        var other = As("cw-hh-1").CreateRequest(
            new CreateRequestInput("p-hh-001", "f-hh-general", "Rent", "50.00", IdempotencyKey: "k"));

        Assert.That(other.Replayed, Is.False);
    }

    [Test, Repeat(5)] // BR-05: submitted by 10 callers at the same moment
    public async Task ParallelDuplicates_CreateOnlyOne()
    {
        ExecuteSql("DELETE FROM AssistanceRequests");   // Repeat does not re-run the setup

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() =>
        {
            try
            {
                Create(MariaRent);
                return "created";
            }
            catch (AppException ex)
            {
                return ex.Code;
            }
        })));

        Assert.That(outcomes.Count(o => o == "created"), Is.EqualTo(1));
        Assert.That(outcomes.Count(o => o == ErrorCodes.DuplicateRequest), Is.EqualTo(9));
        Assert.That(RequestCount(), Is.EqualTo(1));
    }
}
