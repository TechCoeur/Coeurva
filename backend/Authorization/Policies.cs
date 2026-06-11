namespace Coeurva.Api.Authorization;

public static class Policies
{
    public const string OwnerOnly = "OwnerOnly";
    public const string AccountantOrAbove = "AccountantOrAbove";
    public const string StaffOrAbove = "StaffOrAbove";
    public const string ViewerOrAbove = "ViewerOrAbove";
    public const string FinanceAccess = "FinanceAccess";
    public const string AdminOnly = "AdminOnly";
}
