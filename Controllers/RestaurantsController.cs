using Microsoft.AspNetCore.Mvc;
using MySqlConnector;
using Reserdine.Models;

namespace Reserdine.Controllers;

[ApiController]
[Route("api/restaurants")]
public class RestaurantsController(IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public IActionResult GetAll()
    {
        var restaurants = new List<Restaurant>();
        using var connection = new MySqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();

        const string sql = @"SELECT Id, Name, Cuisine, Area, Hours, Availability, AvailableTables, Rating, ImageId, Badge, IsAvailable
            FROM restaurants WHERE IsActive = TRUE ORDER BY Name";
        using var command = new MySqlCommand(sql, connection);
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            restaurants.Add(new Restaurant
            {
                Id = reader.GetString("Id"),
                Name = reader.GetString("Name"),
                Cuisine = reader.GetString("Cuisine"),
                Area = reader.GetString("Area"),
                Hours = reader.GetString("Hours"),
                Tables = reader.GetString("Availability"),
                AvailableTables = reader.IsDBNull(reader.GetOrdinal("AvailableTables"))
                    ? null
                    : reader.GetInt32("AvailableTables"),
                Rating = reader.GetDecimal("Rating"),
                Image = reader.GetString("ImageId"),
                Badge = reader.GetString("Badge"),
                IsAvailable = reader.GetBoolean("IsAvailable")
            });
        }

        return Ok(restaurants);
    }
}
