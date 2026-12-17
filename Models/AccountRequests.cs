using System.ComponentModel.DataAnnotations;

namespace Reserdine.Models;

public class RegisterRequest
{
    [Required, MinLength(3), MaxLength(30), RegularExpression(@"^[A-Za-z0-9_.-]+$")]
    public string Username { get; set; } = "";

    [Required, RegularExpression(@"^[0-9]{11}$", ErrorMessage = "Enter exactly 11 digits."), StringLength(11, MinimumLength = 11)]
    public string Phone { get; set; } = "";

    [Required, MinLength(8), MaxLength(128)]
    public string Password { get; set; } = "";

    [Required, Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = "";
}

public class LoginRequest
{
    [Required, MinLength(3), MaxLength(30), RegularExpression(@"^[A-Za-z0-9_.-]+$")]
    public string Username { get; set; } = "";

    [Required, MinLength(8), MaxLength(128)]
    public string Password { get; set; } = "";
}

public class CreateRestaurantAdminRequest
{
    [Required, MaxLength(50)]
    public string RestaurantId { get; set; } = "";

    [Required, MaxLength(100)]
    public string Name { get; set; } = "";

    [Required, MinLength(3), MaxLength(30), RegularExpression(@"^[A-Za-z0-9_.-]+$")]
    public string Username { get; set; } = "";

    [Required, RegularExpression(@"^[0-9+()\-\s]{7,18}$"), MaxLength(25)]
    public string Phone { get; set; } = "";

    [Required, MinLength(8), MaxLength(128)]
    public string Password { get; set; } = "";
}

public class AssignRestaurantAdminRequest
{
    [Range(1, int.MaxValue)]
    public int CustomerId { get; set; }

    [Required, MaxLength(50)]
    public string RestaurantId { get; set; } = "";
}

public class UpdateRestaurantAvailabilityRequest
{
    [Required, Range(0, 7)]
    public int? AvailableTables { get; set; }
}
