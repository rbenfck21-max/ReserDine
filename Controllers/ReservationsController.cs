using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using MySqlConnector;
using Reserdine.Data;
using Reserdine.Models;

namespace Reserdine.Controllers;

[ApiController]
[Route("api/reservations")]
[Authorize(Roles = AccountRoles.Customer)]
[AutoValidateAntiforgeryToken]
public class ReservationsController(IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public IActionResult GetForCurrentUser()
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
            return Unauthorized();

        var reservations = new List<Reservation>();
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();

        const string sql = @"SELECT r.Id, r.Reference, r.RestaurantId, d.Name AS Restaurant,
                    r.GuestName, r.PhoneNumber, DATE_FORMAT(r.ReservationDate, '%Y-%m-%d') AS BookingDate,
                    r.`Time`, r.GuestCount, r.SpecialRequest, r.Status
                FROM reservations r JOIN restaurants d ON d.Id = r.RestaurantId
                WHERE r.CustomerId = @CustomerId AND r.IsWalkIn = FALSE
                ORDER BY r.ReservationDate DESC, r.CreatedAt DESC";

        using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@CustomerId", customerId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            reservations.Add(ReadReservation(reader));

        return Ok(reservations);
    }

    [HttpPost]
    public IActionResult Create(CreateReservationRequest request)
    {
        if (request.Date!.Value.Date < DateTime.Today)
            return BadRequest(new { message = "Please choose today or a future date." });
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
            return Unauthorized();
        var name = User.Identity?.Name;
        var phone = User.FindFirstValue("Phone");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(phone))
            return Unauthorized();

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();

        var reference = $"RD-{Guid.NewGuid():N}"[..15].ToUpperInvariant();
        var tablesRequired = RestaurantTableInventory.GetTablesRequired(request.Guests);
        using var transaction = connection.BeginTransaction();
        if (!RestaurantTableInventory.TryReserve(connection, transaction, request.RestaurantId, tablesRequired))
        {
            var restaurantAvailable = RestaurantTableInventory.IsRestaurantAvailable(connection, transaction, request.RestaurantId);
            transaction.Rollback();
            return restaurantAvailable
                ? Conflict(new { message = "Not enough tables are available for this reservation." })
                : NotFound(new { message = "This restaurant is not taking reservations." });
        }

        using var command = new MySqlCommand(
            @"INSERT INTO reservations
                (Reference, CustomerId, RestaurantId, GuestName, PhoneNumber, ReservationDate, `Time`, GuestCount, TablesUsed, SpecialRequest, Status, IsWalkIn, CreatedAt)
              VALUES
                (@Reference, @CustomerId, @RestaurantId, @Name, @Phone, @Date, @Time, @Guests, @TablesUsed, @Note, 'Pending', FALSE, NOW())",
            connection,
            transaction);
        command.Parameters.AddWithValue("@Reference", reference);
        command.Parameters.AddWithValue("@CustomerId", customerId);
        command.Parameters.AddWithValue("@RestaurantId", request.RestaurantId);
        command.Parameters.AddWithValue("@Name", name.Trim());
        command.Parameters.AddWithValue("@Phone", NormalizePhone(phone));
        command.Parameters.AddWithValue("@Date", request.Date.Value.Date);
        command.Parameters.AddWithValue("@Time", request.Time);
        command.Parameters.AddWithValue("@Guests", request.Guests);
        command.Parameters.AddWithValue("@TablesUsed", tablesRequired);
        command.Parameters.AddWithValue("@Note", string.IsNullOrWhiteSpace(request.Note) ? DBNull.Value : request.Note.Trim());
        command.ExecuteNonQuery();

        var id = (int)command.LastInsertedId;
        transaction.Commit();
        return Created($"/api/reservations/{id}", new Reservation
        {
            Id = id,
            Reference = reference,
            RestaurantId = request.RestaurantId,
            Restaurant = GetRestaurantName(connection, request.RestaurantId),
            Name = name.Trim(),
            Phone = NormalizePhone(phone),
            Date = request.Date.Value.ToString("yyyy-MM-dd"),
            Time = request.Time,
            Guests = request.Guests,
            Note = request.Note,
            Status = "Pending"
        });
    }

    [HttpPost("{id:int}/cancel")]
    public IActionResult Cancel(int id)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId))
            return Unauthorized();

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var transaction = connection.BeginTransaction();
        int tablesUsed;
        string restaurantId;
        using (var findCommand = new MySqlCommand(
            @"SELECT RestaurantId, TablesUsed FROM reservations
              WHERE Id = @Id AND CustomerId = @CustomerId AND IsWalkIn = FALSE
                AND Status NOT IN ('Cancelled', 'Declined')
              FOR UPDATE",
            connection,
            transaction))
        {
            findCommand.Parameters.AddWithValue("@Id", id);
            findCommand.Parameters.AddWithValue("@CustomerId", customerId);
            using var reader = findCommand.ExecuteReader();
            if (!reader.Read())
            {
                transaction.Rollback();
                return NotFound(new { message = "Reservation not found or already closed." });
            }

            restaurantId = reader.GetString("RestaurantId");
            tablesUsed = reader.GetInt32("TablesUsed");
        }

        using (var updateCommand = new MySqlCommand(
            "UPDATE reservations SET Status = 'Cancelled' WHERE Id = @Id",
            connection,
            transaction))
        {
            updateCommand.Parameters.AddWithValue("@Id", id);
            updateCommand.ExecuteNonQuery();
        }
        RestaurantTableInventory.Restore(connection, transaction, restaurantId, tablesUsed);
        transaction.Commit();

        return Ok(new { id, status = "Cancelled" });
    }

    public static string NormalizePhone(string phone) => new(phone.Where(char.IsDigit).ToArray());

    private static string GetRestaurantName(MySqlConnection connection, string restaurantId)
    {
        using var command = new MySqlCommand("SELECT Name FROM restaurants WHERE Id = @Id", connection);
        command.Parameters.AddWithValue("@Id", restaurantId);
        return command.ExecuteScalar()?.ToString() ?? "Restaurant";
    }

    private static Reservation ReadReservation(MySqlDataReader reader) => new()
    {
        Id = reader.GetInt32("Id"),
        Reference = reader.GetString("Reference"),
        Restaurant = reader.GetString("Restaurant"),
        RestaurantId = reader.GetString("RestaurantId"),
        Name = reader.GetString("GuestName"),
        Phone = reader.GetString("PhoneNumber"),
        Date = reader.GetString("BookingDate"),
        Time = reader.GetString("Time"),
        Guests = reader.GetInt32("GuestCount"),
        Note = reader.IsDBNull(reader.GetOrdinal("SpecialRequest")) ? null : reader.GetString("SpecialRequest"),
        Status = reader.GetString("Status")
    };
}
