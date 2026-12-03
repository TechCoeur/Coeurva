using Coeurva.Api.Entities;
using Coeurva.Api.Models;

namespace Coeurva.Api.Services;

/// <summary>Ledger accounts the realized-FX journal lines post to.</summary>
public sealed record FxJournalAccounts(Guid CashId, Guid ReceivableId, Guid FxGainId, Guid FxLossId);

public interface IFxGainLossService
{
    /// <summary>
    /// Realized FX when a foreign-currency invoice is settled. Amounts are PHP centavos.
    /// Lines are empty (and gain/loss zero) for PHP invoices or payments with no foreign amount/rate.
    /// </summary>
    (long Gain, long Loss, List<JournalEntryLineInput> Lines) CalculateRealizedFx(
        Invoice invoice, Payment payment, FxJournalAccounts accounts);

    /// <summary>Unrealized FX on an outstanding invoice at today's rate. Reported only — never posted to the ledger.</summary>
    (long Gain, long Loss) CalculateUnrealizedFx(Invoice invoice, decimal currentRate);
}

public sealed class FxGainLossService : IFxGainLossService
{
    private static long ToCents(decimal value) => (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);

    public static bool IsForeign(Invoice invoice) =>
        !string.Equals(invoice.Currency, "PHP", StringComparison.OrdinalIgnoreCase)
        && invoice.FxRateUsed is > 0;

    public (long Gain, long Loss, List<JournalEntryLineInput> Lines) CalculateRealizedFx(
        Invoice invoice, Payment payment, FxJournalAccounts accounts)
    {
        var lines = new List<JournalEntryLineInput>();
        if (!IsForeign(invoice) || payment.ForeignAmount <= 0 || payment.FxRate <= 0)
            return (0, 0, lines);

        // DR Cash at the rate on the payment date; CR AR at the rate the invoice was booked at.
        var cashPhp = ToCents(payment.ForeignAmount * payment.FxRate);
        var arPhp   = ToCents(payment.ForeignAmount * invoice.FxRateUsed!.Value);
        var diff    = cashPhp - arPhp;

        var gain = Math.Max(0, diff);
        var loss = Math.Max(0, -diff);

        lines.Add(new(accounts.CashId,       cashPhp, 0,      $"Cash receipt — {payment.ReferenceNumber}"));
        lines.Add(new(accounts.ReceivableId, 0,       arPhp,  $"AR cleared — {payment.ReferenceNumber}"));
        if (gain > 0) lines.Add(new(accounts.FxGainId, 0,    gain, $"Realized FX gain — {payment.ReferenceNumber}"));
        if (loss > 0) lines.Add(new(accounts.FxLossId, loss, 0,    $"Realized FX loss — {payment.ReferenceNumber}"));

        return (gain, loss, lines);
    }

    public (long Gain, long Loss) CalculateUnrealizedFx(Invoice invoice, decimal currentRate)
    {
        if (!IsForeign(invoice) || currentRate <= 0 || invoice.OutstandingBalance <= 0)
            return (0, 0);

        var diff = ToCents(invoice.OutstandingBalance * currentRate)
                 - ToCents(invoice.OutstandingBalance * invoice.FxRateUsed!.Value);

        return (Math.Max(0, diff), Math.Max(0, -diff));
    }
}
