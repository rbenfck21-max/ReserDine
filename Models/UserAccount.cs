namespace Reserdine.Models;

public static class AccountRoles
{
    public const string Customer = "Customer";
    public const string RestaurantAdmin = "RestaurantAdmin";
    public const string SuperAdmin = "SuperAdmin";
}

public class UserAccount
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Username { get; set; } = "";
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = AccountRoles.Customer;
    public string? RestaurantId { get; set; }
}
