using MySqlConnector;

namespace Reserdine.Data;

public static class RestaurantTableInventory
{
    public const int TotalTables = 7;
    public const int SeatsPerTable = 4;

    public static int GetTablesRequired(int guests) => (guests + SeatsPerTable - 1) / SeatsPerTable;

    public static bool TryReserve(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string restaurantId,
        int tablesRequired)
    {
        using var command = new MySqlCommand(
            @"UPDATE restaurants
              SET Availability = CASE
                      WHEN AvailableTables - @TablesRequired = 0 THEN 'Fully booked tonight'
                      WHEN AvailableTables - @TablesRequired = 1 THEN '1 table available'
                      WHEN AvailableTables - @TablesRequired = @TotalTables THEN 'All tables available'
                      ELSE CONCAT(AvailableTables - @TablesRequired, ' tables available')
                  END,
                  IsAvailable = AvailableTables - @TablesRequired > 0,
                  AvailableTables = AvailableTables - @TablesRequired
              WHERE Id = @RestaurantId AND IsActive = TRUE AND IsAvailable = TRUE
                AND AvailableTables >= @TablesRequired",
            connection,
            transaction);
        command.Parameters.AddWithValue("@TablesRequired", tablesRequired);
        command.Parameters.AddWithValue("@TotalTables", TotalTables);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        return command.ExecuteNonQuery() > 0;
    }

    public static void Restore(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string restaurantId,
        int tablesUsed)
    {
        using var command = new MySqlCommand(
            @"UPDATE restaurants
              SET Availability = CASE
                      WHEN LEAST(@TotalTables, COALESCE(AvailableTables, 0) + @TablesUsed) = @TotalTables THEN 'All tables available'
                      WHEN LEAST(@TotalTables, COALESCE(AvailableTables, 0) + @TablesUsed) = 1 THEN '1 table available'
                      ELSE CONCAT(LEAST(@TotalTables, COALESCE(AvailableTables, 0) + @TablesUsed), ' tables available')
                  END,
                  IsAvailable = COALESCE(AvailableTables, 0) + @TablesUsed > 0,
                  AvailableTables = LEAST(@TotalTables, COALESCE(AvailableTables, 0) + @TablesUsed)
              WHERE Id = @RestaurantId",
            connection,
            transaction);
        command.Parameters.AddWithValue("@TotalTables", TotalTables);
        command.Parameters.AddWithValue("@TablesUsed", tablesUsed);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        command.ExecuteNonQuery();
    }

    public static bool IsRestaurantAvailable(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string restaurantId)
    {
        using var command = new MySqlCommand(
            "SELECT IsAvailable FROM restaurants WHERE Id = @RestaurantId AND IsActive = TRUE",
            connection,
            transaction);
        command.Parameters.AddWithValue("@RestaurantId", restaurantId);
        var result = command.ExecuteScalar();
        return result is not null && Convert.ToBoolean(result);
    }
}
