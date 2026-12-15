namespace Coeurva.Api.Authorization;

public static class Policies
{
    public const string OwnerOnly = "OwnerOnly";
    public const string AccountantOrAbove = "AccountantOrAbove";
    public const string StaffOrAbove = "StaffOrAbove";
    public const string ViewerOrAbove = "ViewerOrAbove";
    public const string FinanceAccess = "FinanceAccess";
    /// <summary>Financial reports: Owner, Accountant and Viewer (read-only). Staff is intentionally excluded (OQ-R1).</summary>
    public const string ReportsRead = "ReportsRead";
    public const string AdminOnly = "AdminOnly";
}
