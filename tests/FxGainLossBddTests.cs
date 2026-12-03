using Coeurva.Api.Entities;
using Coeurva.Api.Services;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: FX Gain/Loss Tracking (CRVA-86)
///
///   Scenario: Realized FX gain recorded on payment
///     Given a USD invoice for $1,000 at ₱56/USD (₱56,000)
///     When payment is received at ₱58/USD
///     Then a realized FX gain of ₱2,000 is recorded
///     And journal entry: DR Cash ₱58,000 | CR AR ₱56,000 | CR FX Gain ₱2,000
///
///   Scenario: Unrealized FX loss shown on outstanding invoices
///     Given a USD invoice at ₱58/USD and today's rate is ₱56
///     Then an unrealized FX loss of ₱2,000 is shown
/// </summary>
public class FxGainLossBddTests
{
    private static readonly FxJournalAccounts Accounts = new(
        CashId: Guid.NewGuid(), ReceivableId: Guid.NewGuid(), FxGainId: Guid.NewGuid(), FxLossId: Guid.NewGuid());

    private readonly FxGainLossService _svc = new();

    private static Invoice UsdInvoice(decimal rate, decimal total = 1000m) => new()
    {
        Currency = "USD", Amount = total, OutstandingBalance = total, FxRateUsed = rate, FxRateSource = "live",
    };

    private static Payment UsdPayment(decimal rate, decimal foreign = 1000m) => new()
    {
        ReferenceNumber = "PAY-1", ForeignAmount = foreign, FxRate = rate, Amount = foreign * rate,
    };

    [Fact]
    public void Realized_Gain_WhenPaymentRateIsHigherThanInvoiceRate()
    {
        var (gain, loss, lines) = _svc.CalculateRealizedFx(UsdInvoice(56m), UsdPayment(58m), Accounts);

        Assert.Equal(2_000_00L, gain);
        Assert.Equal(0L, loss);

        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, l => l.AccountId == Accounts.CashId       && l.DebitAmount  == 58_000_00L);
        Assert.Contains(lines, l => l.AccountId == Accounts.ReceivableId && l.CreditAmount == 56_000_00L);
        Assert.Contains(lines, l => l.AccountId == Accounts.FxGainId     && l.CreditAmount == 2_000_00L);
        Assert.Equal(lines.Sum(l => l.DebitAmount), lines.Sum(l => l.CreditAmount)); // balanced
    }

    [Fact]
    public void Realized_Loss_WhenPaymentRateIsLowerThanInvoiceRate()
    {
        var (gain, loss, lines) = _svc.CalculateRealizedFx(UsdInvoice(58m), UsdPayment(56m), Accounts);

        Assert.Equal(0L, gain);
        Assert.Equal(2_000_00L, loss);

        Assert.Contains(lines, l => l.AccountId == Accounts.CashId       && l.DebitAmount  == 56_000_00L);
        Assert.Contains(lines, l => l.AccountId == Accounts.ReceivableId && l.CreditAmount == 58_000_00L);
        Assert.Contains(lines, l => l.AccountId == Accounts.FxLossId     && l.DebitAmount  == 2_000_00L);
        Assert.Equal(lines.Sum(l => l.DebitAmount), lines.Sum(l => l.CreditAmount));
    }

    [Fact]
    public void Realized_NoFxLine_WhenRatesMatch()
    {
        var (gain, loss, lines) = _svc.CalculateRealizedFx(UsdInvoice(56m), UsdPayment(56m), Accounts);

        Assert.Equal(0L, gain);
        Assert.Equal(0L, loss);
        Assert.Equal(2, lines.Count); // just Cash and AR
    }

    [Fact]
    public void PhpInvoice_HasNoFxImpact()
    {
        var invoice = new Invoice { Currency = "PHP", Amount = 5000m, OutstandingBalance = 5000m };

        var realized = _svc.CalculateRealizedFx(invoice, new Payment { Amount = 5000m, ForeignAmount = 0, FxRate = 1m }, Accounts);
        var unrealized = _svc.CalculateUnrealizedFx(invoice, currentRate: 1m);

        Assert.Equal((0L, 0L), (realized.Gain, realized.Loss));
        Assert.Empty(realized.Lines);
        Assert.Equal((0L, 0L), unrealized);
    }

    [Fact]
    public void Unrealized_Loss_WhenCurrentRateIsBelowInvoiceRate()
    {
        var (gain, loss) = _svc.CalculateUnrealizedFx(UsdInvoice(58m), currentRate: 56m);

        Assert.Equal(0L, gain);
        Assert.Equal(2_000_00L, loss);
    }

    [Fact]
    public void Unrealized_Gain_WhenCurrentRateIsAboveInvoiceRate()
    {
        var (gain, loss) = _svc.CalculateUnrealizedFx(UsdInvoice(56m), currentRate: 58m);

        Assert.Equal(2_000_00L, gain);
        Assert.Equal(0L, loss);
    }

    [Fact]
    public void Unrealized_UsesOutstandingBalance_NotOriginalTotal()
    {
        var invoice = UsdInvoice(58m, total: 1000m);
        invoice.OutstandingBalance = 400m; // partially paid

        var (_, loss) = _svc.CalculateUnrealizedFx(invoice, currentRate: 56m);

        Assert.Equal(800_00L, loss);
    }
}
