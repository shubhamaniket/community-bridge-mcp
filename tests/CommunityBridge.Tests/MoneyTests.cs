using CommunityBridge.Core;

namespace CommunityBridge.Tests;

[TestFixture]
public class MoneyTests
{
    [TestCase("300.00", 30000)]
    [TestCase("300", 30000)]
    [TestCase("300.5", 30050)]   // "5" means 50 cents, not 5 cents
    [TestCase("0.01", 1)]
    [TestCase("10000.00", 1_000_000)]
    public void ParseRequestAmount_AcceptsValidAmounts(string text, long expectedCents) // MON-01
    {
        Assert.That(Money.ParseRequestAmount(text), Is.EqualTo(expectedCents));
    }

    [TestCase("0")]
    [TestCase("0.00")]
    [TestCase("-5")]
    [TestCase("10.001")]
    [TestCase("abc")]
    [TestCase("1e3")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("10000.01")]
    [TestCase("1,000.00")]
    [TestCase("300.5\n")]                // trailing newline
    [TestCase("\u0663\u0660\u0660")]     // 300 in Arabic-Indic digits
    public void ParseRequestAmount_RejectsInvalidAmounts(string? text) // MON-01, AC-11
    {
        var ex = Assert.Throws<AppException>(() => Money.ParseRequestAmount(text));
        Assert.That(ex!.Code, Is.EqualTo(ErrorCodes.Validation));
    }

    [TestCase(0, "0.00")]
    [TestCase(5, "0.05")]
    [TestCase(30050, "300.50")]
    [TestCase(970000, "9700.00")]
    public void Format_WritesTwoDecimals(long cents, string expected) // MON-01
    {
        Assert.That(Money.Format(cents), Is.EqualTo(expected));
    }
}
