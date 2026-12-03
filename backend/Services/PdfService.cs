using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Dapper;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Coeurva.Api.Services;

public class PdfService(
    IInvoiceRepository invoiceRepository,
    DapperContext dapperContext,
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<PdfService> logger) : IPdfService
{
    public async Task<byte[]> GenerateInvoicePdfAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken = default)
    {
        var invoice = await invoiceRepository.GetByIdWithLinesAsync(invoiceId, tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Invoice {invoiceId} not found for tenant {tenantId}.");

        using var connection = dapperContext.CreateConnection();

        var tenant = await connection.QuerySingleOrDefaultAsync<Tenant>(
            new CommandDefinition(
                "SELECT * FROM tenants WHERE id = @TenantId",
                new { TenantId = tenantId },
                cancellationToken: cancellationToken));

        Contact? client = null;
        if (invoice.ClientId is { } clientId)
        {
            client = await connection.QuerySingleOrDefaultAsync<Contact>(
                new CommandDefinition(
                    "SELECT * FROM contacts WHERE id = @Id AND tenant_id = @TenantId",
                    new { Id = clientId, TenantId = tenantId },
                    cancellationToken: cancellationToken));
        }

        byte[]? logoBytes = null;
        if (!string.IsNullOrWhiteSpace(tenant?.LogoUrl))
        {
            try
            {
                logoBytes = await httpClient.GetByteArrayAsync(tenant.LogoUrl, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to fetch tenant logo for PDF from {LogoUrl}", tenant.LogoUrl);
            }
        }

        var frontendUrl = configuration["FRONTEND_URL"]?.TrimEnd('/') ?? "https://app.coeurva.com";
        var payUrl = $"{frontendUrl}/pay/{invoiceId}";

        var document = new InvoiceDocument(invoice, tenant, client, logoBytes, payUrl);
        return document.GeneratePdf();
    }

    /// <summary>
    /// The PHP-equivalent line rendered below the total on non-PHP invoice PDFs.
    /// Extracted as a public static member (rather than left inline in the
    /// file-scoped InvoiceDocument type) so its exact wording can be asserted
    /// directly in tests without having to parse rendered PDF glyphs.
    /// </summary>
    public static string FormatPhpEquivalentLine(decimal phpEquivalent, decimal fxRate, string currency, DateTimeOffset issuedDate, string? fxRateSource = null) =>
        string.Equals(fxRateSource, "manual", StringComparison.OrdinalIgnoreCase)
            ? $"PHP Equivalent: ₱{phpEquivalent:N2} at ₱{fxRate:N2}/{currency} (Custom Rate)"
            : $"PHP Equivalent: ₱{phpEquivalent:N2} at ₱{fxRate:N4}/{currency} on {issuedDate:MMM d, yyyy}";
}

file class InvoiceDocument(Invoice invoice, Tenant? tenant, Contact? client, byte[]? logoBytes, string payUrl) : IDocument
{
    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Margin(40);
            page.Size(PageSizes.A4);
            page.DefaultTextStyle(x => x.FontSize(10));

            page.Header().Element(ComposeHeader);
            page.Content().Element(ComposeContent);
            page.Footer().Element(ComposeFooter);
        });
    }

    private void ComposeFooter(IContainer container)
    {
        container.Column(column =>
        {
            column.Item().AlignCenter().Text("Thank you for your business").FontSize(8).FontColor(Colors.Grey.Medium);
            column.Item().AlignCenter().Text(text =>
            {
                if (!string.IsNullOrWhiteSpace(tenant?.ContactEmail))
                    text.Span($"{tenant.ContactEmail}  •  ").FontSize(8).FontColor(Colors.Grey.Medium);
                text.Span(payUrl).FontSize(8).FontColor(Colors.Grey.Medium);
            });
        });
    }

    private void ComposeHeader(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                if (logoBytes is { Length: > 0 })
                    column.Item().Height(80).Image(logoBytes).FitArea();

                column.Item().PaddingTop(5).Text(tenant?.Name ?? "").Bold().FontSize(14);
                if (!string.IsNullOrWhiteSpace(tenant?.Tin))
                    column.Item().Text($"TIN: {tenant.Tin}");
                if (!string.IsNullOrWhiteSpace(tenant?.Address))
                    column.Item().Text(tenant.Address);
            });

            row.ConstantItem(180).Column(column =>
            {
                column.Item().AlignRight().Text("INVOICE").Bold().FontSize(18);
                column.Item().AlignRight().Text(invoice.InvoiceNumber);
                column.Item().AlignRight().Text($"Issued: {invoice.IssuedDate:MMM d, yyyy}");
                if (invoice.DueDate is { } due)
                    column.Item().AlignRight().Text($"Due: {due:MMM d, yyyy}");
                column.Item().AlignRight().Text($"Status: {invoice.Status.ToUpperInvariant()}").Bold();
            });
        });
    }

    private void ComposeContent(IContainer container)
    {
        container.PaddingTop(20).Column(column =>
        {
            column.Item().Text("Bill to").Bold();
            var clientName = client is null ? "" : $"{client.FirstName} {client.LastName}".Trim();
            column.Item().Text(clientName);
            if (!string.IsNullOrWhiteSpace(client?.Email))
                column.Item().Text(client.Email);

            column.Item().PaddingTop(20).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(4);
                    columns.RelativeColumn(1);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(2);
                });

                table.Header(header =>
                {
                    header.Cell().Text("Description").Bold();
                    header.Cell().AlignRight().Text("Qty").Bold();
                    header.Cell().AlignRight().Text("Unit price").Bold();
                    header.Cell().AlignRight().Text("Amount").Bold();
                    header.Cell().ColumnSpan(4).PaddingTop(3).BorderBottom(1).BorderColor(Colors.Grey.Lighten1);
                });

                foreach (var line in invoice.LineItems)
                {
                    table.Cell().PaddingVertical(2).Text(line.Description);
                    table.Cell().PaddingVertical(2).AlignRight().Text(line.Quantity.ToString("0.##"));
                    table.Cell().PaddingVertical(2).AlignRight().Text($"{invoice.Currency} {line.UnitPrice:N2}");
                    table.Cell().PaddingVertical(2).AlignRight().Text($"{invoice.Currency} {line.Amount:N2}");
                }
            });

            column.Item().PaddingTop(15).AlignRight().Width(220).Column(totals =>
            {
                AddTotalRow(totals, "Subtotal", invoice.Subtotal, invoice.Currency);
                if (invoice.DiscountAmount > 0)
                    AddTotalRow(totals, "Discount", -invoice.DiscountAmount, invoice.Currency);
                if (invoice.TaxAmount > 0)
                    AddTotalRow(totals, $"Tax ({invoice.TaxRate:P0})", invoice.TaxAmount, invoice.Currency);

                totals.Item().PaddingTop(4).BorderTop(1).BorderColor(Colors.Grey.Lighten1);
                AddTotalRow(totals, "Total due", invoice.Amount, invoice.Currency, bold: true);

                if (invoice.Currency != "PHP" && invoice.FxRateUsed is { } fxRate)
                {
                    var phpEquivalent = invoice.PhpEquivalentTotal is { } cents
                        ? cents / 100m
                        : invoice.Amount * fxRate;
                    totals.Item().PaddingTop(2).AlignRight().Text(
                        PdfService.FormatPhpEquivalentLine(phpEquivalent, fxRate, invoice.Currency, invoice.IssuedDate, invoice.FxRateSource))
                        .FontSize(8).FontColor(Colors.Grey.Medium);
                }
            });

            if (!string.IsNullOrWhiteSpace(invoice.Notes))
            {
                column.Item().PaddingTop(20).Text("Notes").Bold();
                column.Item().Text(invoice.Notes);
            }
        });
    }

    private static void AddTotalRow(ColumnDescriptor column, string label, decimal amount, string currency, bool bold = false)
    {
        column.Item().Row(row =>
        {
            var labelText = row.RelativeItem().Text(label);
            var amountText = row.RelativeItem().AlignRight().Text($"{currency} {amount:N2}");

            if (bold)
            {
                labelText.Bold();
                amountText.Bold();
            }
        });
    }
}
