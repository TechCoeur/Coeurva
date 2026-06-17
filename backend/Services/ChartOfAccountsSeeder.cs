using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Dapper;

namespace Coeurva.Api.Services;

public interface IChartOfAccountsSeeder
{
    Task SeedAsync(Guid tenantId, CancellationToken cancellationToken = default);
}

public class ChartOfAccountsSeeder(DapperContext dapperContext) : IChartOfAccountsSeeder
{
    public static readonly (string Code, string Name, string Type, string TaxTreatment)[] DefaultAccounts =
    [
        // Assets
        ("1010", "Cash",                              "asset",     "none"),
        ("1020", "Accounts Receivable",               "asset",     "none"),
        ("1030", "Inventory",                         "asset",     "none"),
        ("1040", "Prepaid Expenses",                  "asset",     "none"),
        ("1100", "Fixed Assets",                      "asset",     "none"),

        // Liabilities
        ("2010", "Accounts Payable",                  "liability", "none"),
        ("2020", "VAT Payable",                       "liability", "vat_output"),
        ("2030", "Income Tax Payable",                "liability", "none"),
        ("2040", "SSS/PhilHealth/Pag-IBIG Payable",   "liability", "none"),

        // Equity
        ("3010", "Owner's Capital",                   "equity",    "none"),
        ("3020", "Retained Earnings",                 "equity",    "none"),

        // Revenue
        ("4010", "Service Revenue",                   "revenue",   "vat_output"),
        ("4020", "Sales Revenue",                     "revenue",   "vat_output"),
        ("4030", "Other Income",                      "revenue",   "exempt"),
        ("4040", "FX Gain",                           "revenue",   "none"),

        // Expenses
        ("5010", "Cost of Goods Sold",                "expense",   "none"),
        ("5020", "Salaries and Wages",                "expense",   "none"),
        ("5030", "Rent Expense",                      "expense",   "vat_input"),
        ("5040", "Utilities Expense",                 "expense",   "vat_input"),
        ("5050", "Office Supplies",                   "expense",   "vat_input"),
        ("5060", "FX Loss",                           "expense",   "none"),
    ];

    public async Task SeedAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();

        var now = DateTime.UtcNow;

        var rows = DefaultAccounts.Select(a => new
        {
            Id           = Guid.NewGuid(),
            TenantId     = tenantId,
            AccountCode  = a.Code,
            AccountName  = a.Name,
            AccountType  = a.Type,
            TaxTreatment = a.TaxTreatment,
            CreatedAt    = now,
            UpdatedAt    = now,
        });

        await connection.ExecuteAsync(
            """
            INSERT INTO chart_of_accounts
                (id, tenant_id, account_code, account_name, account_type,
                 tax_treatment, is_system, is_active, is_deleted, created_at, updated_at)
            VALUES
                (@Id, @TenantId, @AccountCode, @AccountName, @AccountType,
                 @TaxTreatment, true, true, false, @CreatedAt, @UpdatedAt)
            ON CONFLICT DO NOTHING
            """,
            rows);
    }
}
