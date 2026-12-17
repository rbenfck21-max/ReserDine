using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using MySqlConnector;
using Reserdine.Data;
using Reserdine.Models;

namespace Reserdine.Controllers;

[ApiController]
[Route("api/staff")]
[Authorize(Roles = AccountRoles.RestaurantAdmin)]
[AutoValidateAntiforgeryToken]
public class StaffController(IConfiguration configuration) : ControllerBase
{
    [HttpGet("restaurant")]
    public IActionResult GetRestaurant()
    {
        var restaurantId = User.FindFirstValue("RestaurantId");
        if (string.IsNullOrWhiteSpace(restaurantId))
            return Forbid();

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            @"SELECT Name, Availability, AvailableTables, IsAvailable
              FROM restaurants WHERE Id = @RestaurantId AND IsActive = TRUE",
            connection);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return NotFound(new { message = "Assigned restaurant not found." });

        return Ok(new
        {
            name = reader.GetString("Name"),
            availability = reader.GetString("Availability"),
            availableTables = reader.IsDBNull(reader.GetOrdinal("AvailableTables"))
                ? (int?)null
                : reader.GetInt32("AvailableTables"),
            isAvailable = reader.GetBoolean("IsAvailable")
        });
    }

    [HttpPut("restaurant/availability")]
    public IActionResult UpdateRestaurantAvailability(UpdateRestaurantAvailabilityRequest request)
    {
        var restaurantId = User.FindFirstValue("RestaurantId");
        if (string.IsNullOrWhiteSpace(restaurantId))
            return Forbid();

        if (request.AvailableTables is not int availableTables)
            return BadRequest(new { message = "Enter the number of available tables." });
        if (availableTables > RestaurantTableInventory.TotalTables)
            return BadRequest(new { message = $"A restaurant can have at most {RestaurantTableInventory.TotalTables} available tables." });

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var command = new MySqlCommand(
            @"UPDATE restaurants
              SET AvailableTables = @AvailableTables,
                  Availability = CASE
                      WHEN @AvailableTables = 0 THEN 'Fully booked tonight'
                      WHEN @AvailableTables = 1 THEN '1 table available'
                      WHEN @AvailableTables = @TotalTables THEN 'All tables available'
                      ELSE CONCAT(@AvailableTables, ' tables available')
                  END,
                  IsAvailable = @AvailableTables > 0
              WHERE Id = @RestaurantId AND IsActive = TRUE",
            connection);
        command.Parameters.AddWithValue("@AvailableTables", availableTables);
        command.Parameters.AddWithValue("@TotalTables", RestaurantTableInventory.TotalTables);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        if (command.ExecuteNonQuery() == 0)
            return NotFound(new { message = "Assigned restaurant not found." });

        return Ok(new
        {
            availableTables,
            availability = availableTables == 0
                ? "Fully booked tonight"
                : availableTables == 1
                    ? "1 table available"
                    : availableTables == RestaurantTableInventory.TotalTables
                        ? "All tables available"
                        : $"{availableTables} tables available",
            isAvailable = availableTables > 0
        });
    }

    [HttpGet("reservations")]
    public IActionResult GetReservations()
    {
        var restaurantId = User.FindFirstValue("RestaurantId");
        if (string.IsNullOrWhiteSpace(restaurantId))
            return Forbid();

        var reservations = new List<Reservation>();
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();

        const string sql = @"SELECT r.Id, r.Reference, r.RestaurantId, d.Name AS Restaurant,
                    r.GuestName, r.PhoneNumber, DATE_FORMAT(r.ReservationDate, '%Y-%m-%d') AS BookingDate,
                    r.`Time`, r.GuestCount, r.Status, r.IsWalkIn, COALESCE(r.TableLabel, 'Assign table') AS TableLabel
                FROM reservations r JOIN restaurants d ON d.Id = r.RestaurantId AND d.IsActive = TRUE
                WHERE r.ReservationDate >= CURDATE() AND r.RestaurantId = @RestaurantId
                ORDER BY r.ReservationDate, r.`Time`";

        using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            reservations.Add(new Reservation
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
                Status = reader.GetString("Status"),
                IsWalkIn = reader.GetBoolean("IsWalkIn"),
                Table = reader.GetString("TableLabel")
            });
        }

        return Ok(reservations);
    }

    [HttpPut("reservations/{id:int}/status")]
    public IActionResult UpdateStatus(int id, UpdateReservationStatusRequest request)
    {
        var restaurantId = User.FindFirstValue("RestaurantId");
        if (string.IsNullOrWhiteSpace(restaurantId))
            return Forbid();

        var allowedStatuses = new[] { "Pending", "Confirmed", "Declined", "Cancelled" };
        var status = allowedStatuses.FirstOrDefault(item => item.Equals(request.Status, StringComparison.OrdinalIgnoreCase));
        if (status == null)
            return BadRequest(new { message = "Choose Pending, Confirmed, Declined, or Cancelled." });

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var transaction = connection.BeginTransaction();
        int tablesUsed;
        string reservationRestaurantId;
        string currentStatus;
        using (var findCommand = new MySqlCommand(
            @"SELECT r.RestaurantId, r.TablesUsed, r.Status FROM reservations r
              JOIN restaurants d ON d.Id = r.RestaurantId AND d.IsActive = TRUE
              WHERE r.Id = @Id AND r.RestaurantId = @RestaurantId
              FOR UPDATE",
            connection,
            transaction))
        {
            findCommand.Parameters.AddWithValue("@Id", id);
            findCommand.Parameters.AddWithValue("@RestaurantId", restaurantId);
            using var reader = findCommand.ExecuteReader();
            if (!reader.Read())
            {
                transaction.Rollback();
                return NotFound(new { message = "Reservation not found." });
            }

            reservationRestaurantId = reader.GetString("RestaurantId");
            tablesUsed = reader.GetInt32("TablesUsed");
            currentStatus = reader.GetString("Status");
        }

        var wasReleased = currentStatus is "Cancelled" or "Declined";
        var willBeReleased = status is "Cancelled" or "Declined";
        if (wasReleased && !willBeReleased &&
            !RestaurantTableInventory.TryReserve(connection, transaction, reservationRestaurantId, tablesUsed))
        {
            transaction.Rollback();
            return Conflict(new { message = "Not enough tables are available to reopen this reservation." });
        }
        if (!wasReleased && willBeReleased)
            RestaurantTableInventory.Restore(connection, transaction, reservationRestaurantId, tablesUsed);

        using (var updateCommand = new MySqlCommand(
            "UPDATE reservations SET Status = @Status WHERE Id = @Id AND RestaurantId = @RestaurantId",
            connection,
            transaction))
        {
            updateCommand.Parameters.AddWithValue("@Status", status);
            updateCommand.Parameters.AddWithValue("@Id", id);
            updateCommand.Parameters.AddWithValue("@RestaurantId", restaurantId);
            updateCommand.ExecuteNonQuery();
        }
        transaction.Commit();

        return Ok(new { id, status });
    }

    [HttpPost("walk-ins")]
    public IActionResult AddWalkIn(CreateWalkInRequest request)
    {
        var restaurantId = User.FindFirstValue("RestaurantId");
        if (string.IsNullOrWhiteSpace(restaurantId))
            return Forbid();

        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        var tablesRequired = RestaurantTableInventory.GetTablesRequired(request.Guests);
        using var transaction = connection.BeginTransaction();
        if (!RestaurantTableInventory.TryReserve(connection, transaction, restaurantId, tablesRequired))
        {
            transaction.Rollback();
            return Conflict(new { message = "Not enough tables are available for this walk-in." });
        }

        var reference = $"WI-{Guid.NewGuid():N}"[..15].ToUpperInvariant();
        using var command = new MySqlCommand(
            @"INSERT INTO reservations
                (Reference, RestaurantId, GuestName, PhoneNumber, ReservationDate, `Time`, GuestCount, TablesUsed, Status, IsWalkIn, TableLabel, CreatedAt)
              VALUES (@Reference, @RestaurantId, @Name, @Phone, @Date, @Time, @Guests, @TablesUsed, 'Confirmed', TRUE, 'Assign table', NOW())",
            connection,
            transaction);
        command.Parameters.AddWithValue("@Reference", reference);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        command.Parameters.AddWithValue("@Name", request.Name.Trim());
        command.Parameters.AddWithValue("@Phone", ReservationsController.NormalizePhone(request.Phone));
        command.Parameters.AddWithValue("@Date", request.Date?.Date ?? DateTime.Today);
        command.Parameters.AddWithValue("@Time", request.Time);
        command.Parameters.AddWithValue("@Guests", request.Guests);
        command.Parameters.AddWithValue("@TablesUsed", tablesRequired);
        command.ExecuteNonQuery();
        transaction.Commit();

        return Ok(new { message = "Walk-in added." });
    }
}
