using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MySqlConnector;
using Reserdine.Models;

namespace Reserdine.Controllers;

[ApiController]
[Route("api/auth")]
[AutoValidateAntiforgeryToken]
public class AuthenticationController(IConfiguration configuration) : ControllerBase
{
    private static readonly PasswordHasher<UserAccount> PasswordHasher = new();

    [HttpGet("antiforgery-token")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult AntiforgeryToken([FromServices] IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { requestToken = tokens.RequestToken });
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var account = new UserAccount
        {
            Name = request.Username.Trim(),
            Username = NormalizeUsername(request.Username),
            Phone = request.Phone.Trim(),
            Role = AccountRoles.Customer
        };
        account.PasswordHash = PasswordHasher.HashPassword(account, request.Password);

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            @"INSERT INTO user_accounts (Name, Username, Phone, PasswordHash, Role)
              VALUES (@Name, @Username, @Phone, @PasswordHash, @Role)", connection);
        command.Parameters.AddWithValue("@Name", account.Name);
        command.Parameters.AddWithValue("@Username", account.Username);
        command.Parameters.AddWithValue("@Phone", account.Phone);
        command.Parameters.AddWithValue("@PasswordHash", account.PasswordHash);
        command.Parameters.AddWithValue("@Role", account.Role);
        try
        {
            command.ExecuteNonQuery();
        }
        catch (MySqlException exception) when (exception.Number == 1062)
        {
            return Conflict(new { message = "That username is already taken." });
        }

        account.Id = (int)command.LastInsertedId;
        await SignIn(account);
        return Ok(ToResponse(account));
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var account = FindByUsername(NormalizeUsername(request.Username));
        if (account is null || PasswordHasher.VerifyHashedPassword(account, account.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
            return Unauthorized(new { message = "Username or password is incorrect." });

        await SignIn(account);
        return Ok(ToResponse(account));
    }

    [HttpGet("me")]
    public async Task<IActionResult> Current()
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return Unauthorized();

        var account = FindById(id);
        if (account is null)
            return Unauthorized();

        var claimRestaurantId = User.FindFirstValue("RestaurantId");
        if (User.FindFirstValue(ClaimTypes.Role) != account.Role ||
            !string.Equals(claimRestaurantId, account.RestaurantId, StringComparison.Ordinal))
        {
            await SignIn(account);
        }

        return Ok(ToResponse(account));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private UserAccount? FindByUsername(string username)
    {
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            @"SELECT Id, Name, Username, Phone, PasswordHash, Role, RestaurantId
              FROM user_accounts WHERE Username = @Username", connection);
        command.Parameters.AddWithValue("@Username", username);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAccount(reader) : null;
    }

    private UserAccount? FindById(int id)
    {
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            @"SELECT Id, Name, Username, Phone, PasswordHash, Role, RestaurantId
              FROM user_accounts WHERE Id = @Id", connection);
        command.Parameters.AddWithValue("@Id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAccount(reader) : null;
    }

    private async Task SignIn(UserAccount account)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new(ClaimTypes.Name, account.Name),
            new(ClaimTypes.Role, account.Role),
            new("Username", account.Username),
            new("Phone", account.Phone)
        };
        if (!string.IsNullOrEmpty(account.RestaurantId))
            claims.Add(new Claim("RestaurantId", account.RestaurantId));

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7) });
    }

    private static object ToResponse(UserAccount account) => new
    {
        id = account.Id,
        name = account.Name,
        username = account.Username,
        phone = account.Phone,
        role = account.Role,
        restaurantId = account.RestaurantId
    };

    private static UserAccount ReadAccount(MySqlDataReader reader) => new()
    {
        Id = reader.GetInt32("Id"),
        Name = reader.GetString("Name"),
        Username = reader.GetString("Username"),
        Phone = reader.GetString("Phone"),
        PasswordHash = reader.GetString("PasswordHash"),
        Role = reader.GetString("Role"),
        RestaurantId = reader.IsDBNull(reader.GetOrdinal("RestaurantId")) ? null : reader.GetString("RestaurantId")
    };

    private static string NormalizeUsername(string username) => username.Trim().ToLowerInvariant();
}
