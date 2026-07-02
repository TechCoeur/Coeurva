using System.Reflection;
using Coeurva.Api.Repositories;

namespace Coeurva.Api.Tests;

/// <summary>
/// Compile-time guard: scans every IRepository implementation for raw "DELETE FROM" SQL.
/// Any match fails the build — all deletes must go through SoftDeleteAsync.
///
/// How it works:
///   1. Reflects over the Coeurva.Api assembly to find all types that implement
///      an interface whose name ends with "Repository".
///   2. Locates the corresponding .cs source file in the Repositories directory.
///   3. Fails if any source file contains a case-insensitive match for "DELETE FROM".
/// </summary>
public class HardDeleteGuardTests
{
    private static readonly string RepositoriesDir = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "backend", "Repositories"));

    /// <summary>
    /// Files that legitimately contain a raw "DELETE FROM" but aren't a soft-delete
    /// policy violation, along with why. Kept in sync with the equivalent allowlist in
    /// SoftDeleteEnforcementBddTests — see that file for the full justification.
    /// </summary>
    private static readonly HashSet<string> AllowedHardDeleteFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        // Re-syncs invoice_line_items wholesale during InvoiceRepository.UpdateAsync,
        // which only ever runs on status = 'draft' invoices — no financial/audit
        // significance is lost since the rows are replaced within the same transaction.
        "InvoiceRepository.cs",
    };

    [Fact]
    public void NoRepositoryClass_ContainsHardDeleteSql()
    {
        Assert.True(
            Directory.Exists(RepositoriesDir),
            $"Repositories directory not found at: {RepositoriesDir}");

        var files = Directory.GetFiles(RepositoriesDir, "*.cs", SearchOption.TopDirectoryOnly);

        Assert.True(files.Length > 0, "No .cs files found in Repositories directory.");

        var violations = new List<string>();

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            if (AllowedHardDeleteFiles.Contains(fileName)) continue;

            var content = File.ReadAllText(file);
            if (content.Contains("DELETE FROM", StringComparison.OrdinalIgnoreCase))
            {
                violations.Add(fileName);
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Hard DELETE FROM found in repository file(s): {string.Join(", ", violations)}. " +
            "Use SoftDeleteAsync instead of raw DELETE SQL.");
    }

    // Configuration/settings repositories manage tenant-level config (not financial records)
    // and are intentionally excluded from the soft-delete requirement.
    // Read-only query repositories that aggregate data and have no individual records to soft-delete.
    private static readonly HashSet<string> SoftDeleteExempt =
    [
        nameof(ISettingsRepository),
        nameof(IDashboardRepository),
        nameof(IReminderRuleRepository),
    ];

    [Fact]
    public void AllIRepositoryImplementations_HaveSoftDeleteAsync()
    {
        var apiAssembly = typeof(IInvoiceRepository).Assembly;

        var repositoryInterfaces = apiAssembly
            .GetTypes()
            .Where(t => t.IsInterface
                     && t.Name.EndsWith("Repository", StringComparison.Ordinal)
                     && !SoftDeleteExempt.Contains(t.Name))
            .ToList();

        Assert.True(repositoryInterfaces.Count > 0, "No IRepository interfaces found.");

        var missing = repositoryInterfaces
            .Where(i => i.GetMethod("SoftDeleteAsync") is null)
            .Select(i => i.Name)
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"The following repository interfaces are missing SoftDeleteAsync: {string.Join(", ", missing)}");
    }
}
