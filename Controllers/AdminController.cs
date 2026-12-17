using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;
using Reserdine.Data;
using Reserdine.Models;

namespace Reserdine.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = AccountRoles.SuperAdmin)]
[AutoValidateAntiforgeryToken]
public class AdminController(IConfiguration configuration) : ControllerBase
{
    private static readonly PasswordHasher<UserAccount> PasswordHasher = new();

    [HttpGet("restaurants")]
    public IActionResult GetRestaurants()
    {
        var restaurants = new List<object>();
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        const string sql = @"SELECT r.Id, r.Name,
                    COALESCE(a.Username, (SELECT Username FROM user_accounts
                        WHERE Role = @SuperAdminRole ORDER BY Id LIMIT 1)) AS AdminUsername
            FROM restaurants r LEFT JOIN user_accounts a
                ON a.RestaurantId = r.Id AND a.Role = @Role
            WHERE r.IsActive = TRUE
            ORDER BY r.Name";
        using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Role", AccountRoles.RestaurantAdmin);
        command.Parameters.AddWithValue("@SuperAdminRole", AccountRoles.SuperAdmin);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            restaurants.Add(new
            {
                id = reader.GetString("Id"),
                name = reader.GetString("Name"),
                adminUsername = reader.IsDBNull(reader.GetOrdinal("AdminUsername")) ? null : reader.GetString("AdminUsername")
            });
        }

        return Ok(restaurants);
    }

    [HttpPost("restaurants/reset-availability")]
    public IActionResult ResetRestaurantAvailability()
    {
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();

        using var countCommand = new MySqlCommand("SELECT COUNT(*) FROM restaurants WHERE IsActive = TRUE", connection);
        var restaurantCount = Convert.ToInt32(countCommand.ExecuteScalar());
        if (restaurantCount == 0)
            return NotFound(new { message = "No restaurants are configured." });

        using var command = new MySqlCommand(
            @"UPDATE restaurants
              SET AvailableTables = @TotalTables,
                  Availability = 'All tables available',
                  IsAvailable = TRUE
              WHERE IsActive = TRUE",
            connection);
        command.Parameters.AddWithValue("@TotalTables", RestaurantTableInventory.TotalTables);
        command.ExecuteNonQuery();

        return Ok(new
        {
            restaurantsReset = restaurantCount,
            availableTables = RestaurantTableInventory.TotalTables,
            availability = "All tables available"
        });
    }

    [HttpGet("reservations")]
    public IActionResult GetReservations()
    {
        var reservations = new List<Reservation>();
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();

        const string sql = @"SELECT r.Id, r.Reference, r.RestaurantId, d.Name AS Restaurant,
                    r.GuestName, r.PhoneNumber, DATE_FORMAT(r.ReservationDate, '%Y-%m-%d') AS BookingDate,
                    r.`Time`, r.GuestCount, r.SpecialRequest, r.Status
                FROM reservations r JOIN restaurants d ON d.Id = r.RestaurantId AND d.IsActive = TRUE
                WHERE r.ReservationDate >= CURDATE() AND r.CustomerId IS NOT NULL AND r.IsWalkIn = FALSE
                ORDER BY r.ReservationDate, r.`Time`, r.CreatedAt";
        using var command = new MySqlCommand(sql, connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            reservations.Add(new Reservation
            {
                Id = reader.GetInt32("Id"),
                Reference = reader.GetString("Reference"),
                RestaurantId = reader.GetString("RestaurantId"),
                Restaurant = reader.GetString("Restaurant"),
                Name = reader.GetString("GuestName"),
                Phone = reader.GetString("PhoneNumber"),
                Date = reader.GetString("BookingDate"),
                Time = reader.GetString("Time"),
                Guests = reader.GetInt32("GuestCount"),
                Note = reader.IsDBNull(reader.GetOrdinal("SpecialRequest")) ? null : reader.GetString("SpecialRequest"),
                Status = reader.GetString("Status")
            });
        }

        return Ok(reservations);
    }

    [HttpPut("reservations/{id:int}/status")]
    public IActionResult UpdateReservationStatus(int id, UpdateReservationStatusRequest request)
    {
        var status = request.Status.Trim().ToLowerInvariant() switch
        {
            "confirmed" => "Confirmed",
            "cancelled" => "Cancelled",
            _ => null
        };
        if (status is null)
            return BadRequest(new { message = "Choose Confirmed or Cancelled." });

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var transaction = connection.BeginTransaction();
        int tablesUsed;
        string restaurantId;
        string currentStatus;
        using (var findCommand = new MySqlCommand(
            @"SELECT r.RestaurantId, r.TablesUsed, r.Status FROM reservations r
              JOIN restaurants d ON d.Id = r.RestaurantId AND d.IsActive = TRUE
              WHERE r.Id = @Id AND r.CustomerId IS NOT NULL AND r.IsWalkIn = FALSE
              FOR UPDATE",
            connection,
            transaction))
        {
            findCommand.Parameters.AddWithValue("@Id", id);
            using var reader = findCommand.ExecuteReader();
            if (!reader.Read())
            {
                transaction.Rollback();
                return NotFound(new { message = "User reservation not found." });
            }

            restaurantId = reader.GetString("RestaurantId");
            tablesUsed = reader.GetInt32("TablesUsed");
            currentStatus = reader.GetString("Status");
        }

        if (currentStatus == status)
        {
            transaction.Commit();
            return Ok(new { id, status });
        }

        var wasReleased = currentStatus is "Cancelled" or "Declined";
        var willBeReleased = status == "Cancelled";
        if (wasReleased && !willBeReleased &&
            !RestaurantTableInventory.TryReserve(connection, transaction, restaurantId, tablesUsed))
        {
            transaction.Rollback();
            return Conflict(new { message = "Not enough tables are available to confirm this reservation." });
        }
        if (!wasReleased && willBeReleased)
            RestaurantTableInventory.Restore(connection, transaction, restaurantId, tablesUsed);

        using (var updateCommand = new MySqlCommand(
            "UPDATE reservations SET Status = @Status WHERE Id = @Id",
            connection,
            transaction))
        {
            updateCommand.Parameters.AddWithValue("@Status", status);
            updateCommand.Parameters.AddWithValue("@Id", id);
            updateCommand.ExecuteNonQuery();
        }
        transaction.Commit();

        return Ok(new { id, status });
    }

    [HttpDelete("reservations/{id:int}")]
    public IActionResult DeleteReservation(int id)
    {
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var transaction = connection.BeginTransaction();

        int tablesUsed;
        string restaurantId;
        string status;
        using (var findCommand = new MySqlCommand(
            @"SELECT r.RestaurantId, r.TablesUsed, r.Status FROM reservations r
              JOIN restaurants d ON d.Id = r.RestaurantId AND d.IsActive = TRUE
              WHERE r.Id = @Id AND r.CustomerId IS NOT NULL AND r.IsWalkIn = FALSE
              FOR UPDATE",
            connection,
            transaction))
        {
            findCommand.Parameters.AddWithValue("@Id", id);
            using var reader = findCommand.ExecuteReader();
            if (!reader.Read())
            {
                transaction.Rollback();
                return NotFound(new { message = "User reservation not found." });
            }

            restaurantId = reader.GetString("RestaurantId");
            tablesUsed = reader.GetInt32("TablesUsed");
            status = reader.GetString("Status");
        }

        if (status is not ("Cancelled" or "Declined"))
            RestaurantTableInventory.Restore(connection, transaction, restaurantId, tablesUsed);

        using (var deleteCommand = new MySqlCommand(
            "DELETE FROM reservations WHERE Id = @Id AND CustomerId IS NOT NULL AND IsWalkIn = FALSE",
            connection,
            transaction))
        {
            deleteCommand.Parameters.AddWithValue("@Id", id);
            if (deleteCommand.ExecuteNonQuery() != 1)
            {
                transaction.Rollback();
                return NotFound(new { message = "User reservation not found." });
            }
        }

        transaction.Commit();
        return Ok(new { id });
    }

    [HttpGet("customers")]
    public IActionResult GetCustomers()
    {
        var customers = new List<object>();
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            "SELECT Id, Name, Username FROM user_accounts WHERE Role = @Role ORDER BY Username", connection);
        command.Parameters.AddWithValue("@Role", AccountRoles.Customer);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            customers.Add(new
            {
                id = reader.GetInt32("Id"),
                name = reader.GetString("Name"),
                username = reader.GetString("Username")
            });
        }

        return Ok(customers);
    }

    [HttpPost("restaurant-admins")]
    public IActionResult CreateRestaurantAdmin(CreateRestaurantAdminRequest request)
    {
        var account = new UserAccount
        {
            Name = request.Name.Trim(),
            Username = request.Username.Trim().ToLowerInvariant(),
            Phone = request.Phone.Trim(),
            Role = AccountRoles.RestaurantAdmin,
            RestaurantId = request.RestaurantId
        };
        account.PasswordHash = PasswordHasher.HashPassword(account, request.Password);

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            @"INSERT INTO user_accounts (Name, Username, Phone, PasswordHash, Role, RestaurantId)
              SELECT @Name, @Username, @Phone, @PasswordHash, @Role, Id
              FROM restaurants WHERE Id = @RestaurantId AND IsActive = TRUE
                AND NOT EXISTS (SELECT 1 FROM user_accounts WHERE RestaurantId = @RestaurantId)", connection);
        command.Parameters.AddWithValue("@Name", account.Name);
        command.Parameters.AddWithValue("@Username", account.Username);
        command.Parameters.AddWithValue("@Phone", account.Phone);
        command.Parameters.AddWithValue("@PasswordHash", account.PasswordHash);
        command.Parameters.AddWithValue("@Role", account.Role);
        command.Parameters.AddWithValue("@RestaurantId", account.RestaurantId);

        try
        {
            if (command.ExecuteNonQuery() == 0)
                return Conflict(new { message = "Restaurant not found or an admin is already assigned." });
        }
        catch (MySqlException exception) when (exception.Number == 1062)
        {
            return Conflict(new { message = "This username is already taken or the restaurant already has an admin." });
        }

        return Created("/api/admin/restaurants", new
        {
            restaurantId = account.RestaurantId,
            name = account.Name,
            username = account.Username
        });
    }

    [HttpPost("restaurant-admins/assign")]
    public IActionResult AssignExistingCustomer(AssignRestaurantAdminRequest request)
    {
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var transaction = connection.BeginTransaction();

        using (var restaurantCommand = new MySqlCommand(
            "SELECT Id FROM restaurants WHERE Id = @RestaurantId AND IsActive = TRUE FOR UPDATE", connection, transaction))
        {
            restaurantCommand.Parameters.AddWithValue("@RestaurantId", request.RestaurantId);
            if (restaurantCommand.ExecuteScalar() is null)
                return Conflict(new { message = "Restaurant not found." });
        }

        using (var customerCommand = new MySqlCommand(
            "SELECT Id FROM user_accounts WHERE Id = @CustomerId AND Role = @CustomerRole FOR UPDATE",
            connection,
            transaction))
        {
            customerCommand.Parameters.AddWithValue("@CustomerId", request.CustomerId);
            customerCommand.Parameters.AddWithValue("@CustomerRole", AccountRoles.Customer);
            if (customerCommand.ExecuteScalar() is null)
                return Conflict(new { message = "Customer account not found or already assigned." });
        }

        using (var adminCommand = new MySqlCommand(
            "SELECT Id FROM user_accounts WHERE RestaurantId = @RestaurantId LIMIT 1 FOR UPDATE",
            connection,
            transaction))
        {
            adminCommand.Parameters.AddWithValue("@RestaurantId", request.RestaurantId);
            if (adminCommand.ExecuteScalar() is not null)
                return Conflict(new { message = "This restaurant already has an admin." });
        }

        using var updateCommand = new MySqlCommand(
            @"UPDATE user_accounts SET Role = @AdminRole, RestaurantId = @RestaurantId
              WHERE Id = @CustomerId AND Role = @CustomerRole",
            connection,
            transaction);
        updateCommand.Parameters.AddWithValue("@AdminRole", AccountRoles.RestaurantAdmin);
        updateCommand.Parameters.AddWithValue("@RestaurantId", request.RestaurantId);
        updateCommand.Parameters.AddWithValue("@CustomerId", request.CustomerId);
        updateCommand.Parameters.AddWithValue("@CustomerRole", AccountRoles.Customer);
        try
        {
            if (updateCommand.ExecuteNonQuery() == 0)
                return Conflict(new { message = "Customer account not found or already assigned." });
            transaction.Commit();
        }
        catch (MySqlException exception) when (exception.Number == 1062)
        {
            transaction.Rollback();
            return Conflict(new { message = "This restaurant already has an admin." });
        }

        return NoContent();
    }
}
