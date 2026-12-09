namespace CafeWeb.Security;

public static class SecurityRoles
{
    public const string Admin = "Admin";
    public const string Staff = "Staff";
    public const string Customer = "Customer";

    public static readonly string[] All = [Customer, Staff, Admin];

    public static bool IsValid(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        All.Contains(role.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string? role)
    {
        if (string.Equals(role, Admin, StringComparison.OrdinalIgnoreCase))
        {
            return Admin;
        }

        if (string.Equals(role, Staff, StringComparison.OrdinalIgnoreCase))
        {
            return Staff;
        }

        return Customer;
    }

    public static class Policies
    {
        public const string RequireAdmin = "RequireAdmin";
        public const string RequireStaffOrAdmin = "RequireStaffOrAdmin";
        public const string RequireAuthenticated = "RequireAuthenticated";
    }
}
