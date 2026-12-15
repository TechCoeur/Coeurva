namespace Coeurva.Api.Services.Tax;

// ─────────────────────────────────────────────────────────────────────────────────────────────
// CRVA-97 BIR tax SUMMARIES — decision support only. NOT an official BIR form and NOT e-filing.
// Every rate and rule below is PROPOSED and awaiting confirmation by a qualified Philippine tax
// advisor (OQ-104-1..4). Rates are inputs (tenant tax profile), never constants in this file.
// Rounding: half-up (away from zero) to the centavo, applied per document line so that drill-down
// rows always sum exactly to the reported totals.
// ─────────────────────────────────────────────────────────────────────────────────────────────

public static class BirDisclaimer
{
    /// <summary>Wording pending legal approval (FR-104-9).</summary>
    public const string Text =
        "Prepared by Coeurva for review — a decision-support summary, not an official BIR form or filing. " +
        "Figures depend on the tax profile and classifications in your books and must be verified by a qualified tax professional before filing.";
}

public record BirTaxProfile(bool VatRegistered, decimal VatRate, decimal PercentageTaxRate);

public static class VatTreatment
{
    public const string Vatable = "vatable";
    public const string ZeroRated = "zero_rated";
    public const string Exempt = "exempt";
    public static readonly string[] All = [Vatable, ZeroRated, Exempt];
}

/// <summary>An issued, non-void invoice in the period. Peso amounts are in the invoice currency; FxRate converts to PHP.</summary>
public record BirInvoice(
    Guid Id, string Number, DateOnly IssuedDate, string? Client, string Currency,
    decimal NetAmount, decimal TaxAmount, decimal TaxRate, decimal FxRate, string? StoredTreatment, bool ClientMissingTin);

/// <summary>A debit line on an expense account flagged vat_input, VAT-inclusive, already in PHP centavos.</summary>
public record BirPurchase(Guid EntryId, Guid LineId, DateOnly Date, string Reference, string Account, long GrossCentavos);

/// <summary>Net ledger movement of a revenue/expense account in the period (centavos, natural sign: positive = income/expense).</summary>
public record BirLedgerAccount(Guid AccountId, string Code, string Name, string Type, long AmountCentavos);

public record BirDrillRow(string Kind, Guid Id, string Reference, DateOnly? Date, string Description, long AmountCentavos);

public record BirQualityIssue(string Code, string Severity, string Message, Guid? InvoiceId, string? Reference);

public record VatSummary(
    long VatableSales, long ZeroRatedSales, long ExemptSales, long UnclassifiedSales,
    long OutputVat, long InputVat, long VatPayable, bool IsCreditable);

public record PercentageTaxSummary(long GrossReceipts, decimal Rate, long Tax);

public record IncomeTaxBaseSummary(long GrossIncome, long AllowableExpenses, long TaxableIncomeEstimate, string Method);

public record BirReport(
    DateOnly From, DateOnly To, DateTimeOffset GeneratedAt, string Currency,
    BirTaxProfile Profile,
    VatSummary? Vat, PercentageTaxSummary? PercentageTax, IncomeTaxBaseSummary IncomeTaxBase,
    List<BirQualityIssue> DataQuality, string Disclaimer);

public static class BirTaxCalculator
{
    public static long RoundHalfUp(decimal v) => (long)Math.Round(v, 0, MidpointRounding.AwayFromZero);

    public static long ToCentavos(decimal amount, decimal fx) => RoundHalfUp(amount * fx * 100m);

    public static string? ResolveTreatment(BirInvoice i) =>
        i.StoredTreatment ?? (i.TaxRate > 0 || i.TaxAmount > 0 ? VatTreatment.Vatable : null);

    /// <summary>Splits a VAT-inclusive gross into (net, vat); vat = gross − net so the two always add back to gross.</summary>
    public static (long Net, long Vat) SplitInclusive(long grossCentavos, decimal vatRate)
    {
        var net = RoundHalfUp(grossCentavos / (1m + vatRate));
        return (net, grossCentavos - net);
    }

    public static BirReport Build(
        BirTaxProfile profile,
        IReadOnlyCollection<BirInvoice> invoices,
        IReadOnlyCollection<BirPurchase> purchases,
        IReadOnlyCollection<BirLedgerAccount> ledger,
        DateOnly from, DateOnly to, string currency, DateTimeOffset generatedAt)
    {
        long vatable = 0, zero = 0, exempt = 0, unclassified = 0, output = 0, receipts = 0;
        foreach (var i in invoices)
        {
            var net = ToCentavos(i.NetAmount, i.FxRate);
            var vat = ToCentavos(i.TaxAmount, i.FxRate);
            receipts += net + vat;
            switch (ResolveTreatment(i))
            {
                case VatTreatment.Vatable: vatable += net; output += vat; break;
                case VatTreatment.ZeroRated: zero += net; break;
                case VatTreatment.Exempt: exempt += net; break;
                default: unclassified += net; break;
            }
        }

        VatSummary? vatSummary = null;
        PercentageTaxSummary? pct = null;
        if (profile.VatRegistered)
        {
            var input = purchases.Sum(p => SplitInclusive(p.GrossCentavos, profile.VatRate).Vat);
            var payable = output - input;
            vatSummary = new VatSummary(vatable, zero, exempt, unclassified, output, input, payable, payable < 0);
        }
        else
        {
            var tax = RoundHalfUp(receipts * profile.PercentageTaxRate);
            pct = new PercentageTaxSummary(receipts, profile.PercentageTaxRate, tax);
        }

        var income = ledger.Where(l => l.Type == "revenue").Sum(l => l.AmountCentavos);
        var expenses = ledger.Where(l => l.Type is "expense" or "cogs").Sum(l => l.AmountCentavos);
        var itb = new IncomeTaxBaseSummary(income, expenses, income - expenses, "itemised");

        return new BirReport(from, to, generatedAt, currency, profile, vatSummary, pct, itb,
            Quality(profile, invoices), BirDisclaimer.Text);
    }

    public static List<BirQualityIssue> Quality(BirTaxProfile profile, IEnumerable<BirInvoice> invoices)
    {
        var issues = new List<BirQualityIssue>();
        foreach (var i in invoices)
        {
            var t = ResolveTreatment(i);
            if (t is null)
                issues.Add(new("no_tax_treatment", "warning",
                    $"Invoice {i.Number} has no VAT treatment (0% tax and not classified as zero-rated or exempt).", i.Id, i.Number));
            else if (t != VatTreatment.Vatable && i.TaxAmount > 0)
                issues.Add(new("tax_on_non_vatable", "warning",
                    $"Invoice {i.Number} is {t.Replace('_', '-')} but carries tax.", i.Id, i.Number));
            else if (profile.VatRegistered && t == VatTreatment.Vatable && i.TaxAmount == 0)
                issues.Add(new("vatable_without_tax", "warning",
                    $"Invoice {i.Number} is classified VATable but has no tax amount.", i.Id, i.Number));
            if (profile.VatRegistered && t == VatTreatment.Vatable && i.ClientMissingTin)
                issues.Add(new("client_missing_tin", "info",
                    $"Invoice {i.Number}: the client has no TIN recorded.", i.Id, i.Number));
        }
        return issues;
    }

    /// <summary>Source rows for a figure. Row amounts sum exactly to the matching total in <see cref="Build"/>.</summary>
    public static List<BirDrillRow> Drilldown(
        string section, BirTaxProfile profile,
        IReadOnlyCollection<BirInvoice> invoices, IReadOnlyCollection<BirPurchase> purchases, IReadOnlyCollection<BirLedgerAccount> ledger)
    {
        BirDrillRow Inv(BirInvoice i, long amt) => new("invoice", i.Id, i.Number, i.IssuedDate, i.Client ?? "", amt);
        IEnumerable<BirDrillRow> Sales(string? treatment) => invoices
            .Where(i => ResolveTreatment(i) == treatment)
            .Select(i => Inv(i, ToCentavos(i.NetAmount, i.FxRate)));

        return section switch
        {
            "vatable_sales" => Sales(VatTreatment.Vatable).ToList(),
            "zero_rated_sales" => Sales(VatTreatment.ZeroRated).ToList(),
            "exempt_sales" => Sales(VatTreatment.Exempt).ToList(),
            "unclassified_sales" => Sales(null).ToList(),
            "output_vat" => invoices.Where(i => ResolveTreatment(i) == VatTreatment.Vatable)
                .Select(i => Inv(i, ToCentavos(i.TaxAmount, i.FxRate))).ToList(),
            "input_vat" => purchases.Select(p =>
                new BirDrillRow("journal_line", p.LineId, p.Reference, p.Date, p.Account, SplitInclusive(p.GrossCentavos, profile.VatRate).Vat)).ToList(),
            "gross_receipts" => invoices.Select(i => Inv(i, ToCentavos(i.NetAmount, i.FxRate) + ToCentavos(i.TaxAmount, i.FxRate))).ToList(),
            "gross_income" => ledger.Where(l => l.Type == "revenue")
                .Select(l => new BirDrillRow("account", l.AccountId, l.Code, null, l.Name, l.AmountCentavos)).ToList(),
            "allowable_expenses" => ledger.Where(l => l.Type is "expense" or "cogs")
                .Select(l => new BirDrillRow("account", l.AccountId, l.Code, null, l.Name, l.AmountCentavos)).ToList(),
            _ => [],
        };
    }
}
