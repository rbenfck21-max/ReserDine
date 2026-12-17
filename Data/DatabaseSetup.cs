using MySqlConnector;
using Microsoft.AspNetCore.Identity;
using Reserdine.Models;

namespace Reserdine.Data;

public static class DatabaseSetup
{
    public static void CreateTables(string connectionString)
    {
        var settings = new MySqlConnectionStringBuilder(connectionString);
        var databaseName = settings.Database;
        if (string.IsNullOrWhiteSpace(databaseName))
            throw new InvalidOperationException("The connection string is missing a database name.");

        settings.Database = null;
        using var connection = new MySqlConnection(settings.ConnectionString);
        connection.Open();

        using (var createDatabaseCommand = new MySqlCommand(
            $"CREATE DATABASE IF NOT EXISTS `{databaseName.Replace("`", "``")}`",
            connection))
        {
            createDatabaseCommand.ExecuteNonQuery();
        }

        using (var useDatabaseCommand = new MySqlCommand(
            $"USE `{databaseName.Replace("`", "``")}`",
            connection))
        {
            useDatabaseCommand.ExecuteNonQuery();
        }

        var sql = @"
            CREATE TABLE IF NOT EXISTS restaurants (
                Id VARCHAR(50) PRIMARY KEY,
                Name VARCHAR(120) NOT NULL,
                Cuisine VARCHAR(50) NOT NULL,
                Area VARCHAR(80) NOT NULL,
                Hours VARCHAR(80) NOT NULL,
                Availability VARCHAR(100) NOT NULL,
                AvailableTables INT NULL,
                ImageId VARCHAR(120) NOT NULL,
                Badge VARCHAR(80) NOT NULL,
                Rating DECIMAL(3,1) NOT NULL,
                IsAvailable BOOLEAN NOT NULL,
                IsActive BOOLEAN NOT NULL DEFAULT TRUE
            );

            CREATE TABLE IF NOT EXISTS user_accounts (
                Id INT AUTO_INCREMENT PRIMARY KEY,
                Name VARCHAR(100) NOT NULL,
                Username VARCHAR(50) NOT NULL,
                Email VARCHAR(254) NULL,
                Phone VARCHAR(25) NOT NULL DEFAULT '',
                PasswordHash VARCHAR(512) NOT NULL,
                Role VARCHAR(30) NOT NULL,
                RestaurantId VARCHAR(50) NULL UNIQUE,
                CreatedAt DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                UNIQUE KEY UX_user_accounts_Username (Username),
                UNIQUE KEY UX_user_accounts_Email (Email),
                FOREIGN KEY (RestaurantId) REFERENCES restaurants(Id)
            );

            CREATE TABLE IF NOT EXISTS reservations (
                Id INT AUTO_INCREMENT PRIMARY KEY,
                Reference VARCHAR(20) NOT NULL UNIQUE,
                CustomerId INT NULL,
                RestaurantId VARCHAR(50) NOT NULL,
                GuestName VARCHAR(100) NOT NULL,
                PhoneNumber VARCHAR(25) NOT NULL,
                ReservationDate DATE NOT NULL,
                `Time` VARCHAR(20) NOT NULL,
                GuestCount INT NOT NULL,
                TablesUsed INT NOT NULL DEFAULT 1,
                SpecialRequest VARCHAR(500),
                Status VARCHAR(20) NOT NULL,
                IsWalkIn BOOLEAN NOT NULL DEFAULT FALSE,
                TableLabel VARCHAR(40),
                CreatedAt DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                CONSTRAINT FK_reservations_user_accounts FOREIGN KEY (CustomerId) REFERENCES user_accounts(Id),
                FOREIGN KEY (RestaurantId) REFERENCES restaurants(Id)
            );

            INSERT IGNORE INTO restaurants
                (Id, Name, Cuisine, Area, Hours, Availability, ImageId, Badge, Rating, IsAvailable)
            VALUES
                ('grill', 'Sample Grill House', 'Filipino', 'Makati', 'Open until 10 PM', 'Tables available', 'photo-1517248135467-4c7edcad34c4', 'LOCAL FAVORITE', 4.9, TRUE),
                ('seafood', 'Sample Seafood Kitchen', 'Seafood', 'Pasay', 'Open until 9 PM', '2 tables left', 'photo-1559339352-11d035aa65de', 'FRESH FROM THE COAST', 4.8, TRUE),
                ('cafe', 'Sample Café', 'Cafe', 'BGC', 'Open until 8 PM', 'Fully booked tonight', 'photo-1554118811-1e0d58224f24', 'SLOW DOWN HERE', 4.7, FALSE);

            INSERT IGNORE INTO reservations
                (Reference, RestaurantId, GuestName, PhoneNumber, ReservationDate, `Time`, GuestCount, Status, TableLabel)
            SELECT 'DEMO-6PM-0001', 'grill', 'Guest A', '', CURDATE(), '6:00 PM', 2, 'Confirmed', 'Table 2'
            WHERE NOT EXISTS (SELECT 1 FROM reservations);

            INSERT IGNORE INTO reservations
                (Reference, RestaurantId, GuestName, PhoneNumber, ReservationDate, `Time`, GuestCount, Status, TableLabel)
            VALUES ('DEMO-7PM-0002', 'grill', 'Guest B', '', CURDATE(), '7:00 PM', 4, 'Pending', 'Table 5'),
                   ('DEMO-8PM-0003', 'grill', 'Guest C', '', CURDATE(), '8:00 PM', 6, 'Confirmed', 'Table 1');";

        using var command = new MySqlCommand(sql, connection);
        command.ExecuteNonQuery();

        EnsureRestaurantAvailableTablesColumn(connection);
        EnsureRestaurantActiveColumn(connection);
        EnsureOnlyCafeIsActive(connection);
        EnsureRestaurantTableInventory(connection);
        EnsureReservationTablesUsedColumn(connection);
        EnsureUsernameColumn(connection);
        EnsureReservationCustomerColumn(connection);
        EnsureReservationCustomerForeignKey(connection);
    }

    private static void EnsureRestaurantAvailableTablesColumn(MySqlConnection connection)
    {
        using (var checkCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.columns
              WHERE table_schema = DATABASE() AND table_name = 'restaurants' AND column_name = 'AvailableTables'",
            connection))
        {
            if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
            {
                using var alterCommand = new MySqlCommand(
                    "ALTER TABLE restaurants ADD COLUMN AvailableTables INT NULL AFTER Availability",
                    connection);
                alterCommand.ExecuteNonQuery();
            }
        }
    }

    private static void EnsureRestaurantActiveColumn(MySqlConnection connection)
    {
        using var checkCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.columns
              WHERE table_schema = DATABASE() AND table_name = 'restaurants' AND column_name = 'IsActive'",
            connection);
        if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
        {
            using var alterCommand = new MySqlCommand(
                "ALTER TABLE restaurants ADD COLUMN IsActive BOOLEAN NOT NULL DEFAULT TRUE AFTER IsAvailable",
                connection);
            alterCommand.ExecuteNonQuery();
        }
    }

    private static void EnsureOnlyCafeIsActive(MySqlConnection connection)
    {
        const string activeRestaurantId = "cafe";
        using (var checkCommand = new MySqlCommand(
            "SELECT COUNT(*) FROM restaurants WHERE Id = @RestaurantId",
            connection))
        {
            checkCommand.Parameters.AddWithValue("@RestaurantId", activeRestaurantId);
            if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
                throw new InvalidOperationException($"The configured restaurant '{activeRestaurantId}' was not found.");
        }

        using var updateCommand = new MySqlCommand(
            "UPDATE restaurants SET IsActive = (Id = @RestaurantId)",
            connection);
        updateCommand.Parameters.AddWithValue("@RestaurantId", activeRestaurantId);
        updateCommand.ExecuteNonQuery();
    }

    private static void EnsureRestaurantTableInventory(MySqlConnection connection)
    {
        using var command = new MySqlCommand(
            @"UPDATE restaurants
              SET AvailableTables = @TotalTables,
                  Availability = 'All tables available',
                  IsAvailable = TRUE
              WHERE AvailableTables IS NULL OR Availability IN ('Tables available', '2 tables left')",
            connection);
        command.Parameters.AddWithValue("@TotalTables", RestaurantTableInventory.TotalTables);
        command.ExecuteNonQuery();
    }

    private static void EnsureReservationTablesUsedColumn(MySqlConnection connection)
    {
        using var checkCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.columns
              WHERE table_schema = DATABASE() AND table_name = 'reservations' AND column_name = 'TablesUsed'",
            connection);
        if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
        {
            using var alterCommand = new MySqlCommand(
                "ALTER TABLE reservations ADD COLUMN TablesUsed INT NOT NULL DEFAULT 1 AFTER GuestCount",
                connection);
            alterCommand.ExecuteNonQuery();
        }
    }

    public static void EnsureBootstrapSuperAdmin(string connectionString, string username, string password)
    {
        var normalizedUsername = username.Trim().ToLowerInvariant();
        using var connection = new MySqlConnection(connectionString);
        connection.Open();

        using (var existingCommand = new MySqlCommand(
            "SELECT Role FROM user_accounts WHERE Username = @Username", connection))
        {
            existingCommand.Parameters.AddWithValue("@Username", normalizedUsername);
            var existingRole = existingCommand.ExecuteScalar()?.ToString();
            if (existingRole is not null)
            {
                if (existingRole != AccountRoles.SuperAdmin)
                    throw new InvalidOperationException("The configured bootstrap username already belongs to a non-super-admin account.");

                return;
            }
        }

        var account = new UserAccount { Username = normalizedUsername, Role = AccountRoles.SuperAdmin };
        account.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(account, password);
        using var insertCommand = new MySqlCommand(
            @"INSERT INTO user_accounts (Name, Username, PasswordHash, Role)
              VALUES ('ReserDine Super Admin', @Username, @PasswordHash, @Role)", connection);
        insertCommand.Parameters.AddWithValue("@Username", account.Username);
        insertCommand.Parameters.AddWithValue("@PasswordHash", account.PasswordHash);
        insertCommand.Parameters.AddWithValue("@Role", account.Role);
        insertCommand.ExecuteNonQuery();
    }

    public static string? EnsureBootstrapRestaurantAdmin(
        string connectionString,
        string username,
        string restaurantId)
    {
        var normalizedUsername = username.Trim().ToLowerInvariant();
        var normalizedRestaurantId = restaurantId.Trim();
        using var connection = new MySqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        using (var restaurantCommand = new MySqlCommand(
            "SELECT Id FROM restaurants WHERE Id = @RestaurantId FOR UPDATE",
            connection,
            transaction))
        {
            restaurantCommand.Parameters.AddWithValue("@RestaurantId", normalizedRestaurantId);
            if (restaurantCommand.ExecuteScalar() is null)
                return "Bootstrap restaurant admin configuration references an unknown restaurant.";
        }

        int customerId;
        string role;
        string? assignedRestaurantId;
        using (var accountCommand = new MySqlCommand(
            "SELECT Id, Role, RestaurantId FROM user_accounts WHERE Username = @Username FOR UPDATE",
            connection,
            transaction))
        {
            accountCommand.Parameters.AddWithValue("@Username", normalizedUsername);
            using var reader = accountCommand.ExecuteReader();
            if (!reader.Read())
                return "Bootstrap restaurant admin account was not found. Create the customer account first.";

            customerId = reader.GetInt32("Id");
            role = reader.GetString("Role");
            assignedRestaurantId = reader.IsDBNull(reader.GetOrdinal("RestaurantId"))
                ? null
                : reader.GetString("RestaurantId");
        }

        if (role == AccountRoles.RestaurantAdmin && assignedRestaurantId == normalizedRestaurantId)
            return null;
        if (role != AccountRoles.Customer)
            return "Bootstrap restaurant admin account is not an unassigned customer account.";

        using (var assignedAdminCommand = new MySqlCommand(
            "SELECT Id FROM user_accounts WHERE RestaurantId = @RestaurantId LIMIT 1 FOR UPDATE",
            connection,
            transaction))
        {
            assignedAdminCommand.Parameters.AddWithValue("@RestaurantId", normalizedRestaurantId);
            if (assignedAdminCommand.ExecuteScalar() is not null)
                return "The configured restaurant already has an admin; no account was changed.";
        }

        using var updateCommand = new MySqlCommand(
            @"UPDATE user_accounts SET Role = @AdminRole, RestaurantId = @RestaurantId
              WHERE Id = @CustomerId AND Role = @CustomerRole",
            connection,
            transaction);
        updateCommand.Parameters.AddWithValue("@AdminRole", AccountRoles.RestaurantAdmin);
        updateCommand.Parameters.AddWithValue("@RestaurantId", normalizedRestaurantId);
        updateCommand.Parameters.AddWithValue("@CustomerId", customerId);
        updateCommand.Parameters.AddWithValue("@CustomerRole", AccountRoles.Customer);
        try
        {
            if (updateCommand.ExecuteNonQuery() == 0)
                return "Bootstrap restaurant admin account was not changed.";
            transaction.Commit();
        }
        catch (MySqlException exception) when (exception.Number == 1062)
        {
            transaction.Rollback();
            return "The configured restaurant already has an admin; no account was changed.";
        }

        return null;
    }

    private static void EnsureUsernameColumn(MySqlConnection connection)
    {
        using (var checkCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.columns
              WHERE table_schema = DATABASE() AND table_name = 'user_accounts' AND column_name = 'Username'",
            connection))
        {
            if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
            {
                using var alterCommand = new MySqlCommand(
                    "ALTER TABLE user_accounts ADD COLUMN Username VARCHAR(50) NULL AFTER Name", connection);
                alterCommand.ExecuteNonQuery();
            }
        }

        using (var updateCommand = new MySqlCommand(
            @"UPDATE user_accounts
              SET Username = LOWER(SUBSTRING_INDEX(Email, '@', 1))
              WHERE (Username IS NULL OR Username = '') AND Email IS NOT NULL
                AND SUBSTRING_INDEX(Email, '@', 1) REGEXP '^[A-Za-z0-9_.-]{3,30}$'",
            connection))
        {
            updateCommand.ExecuteNonQuery();
        }

        using (var duplicateCommand = new MySqlCommand(
            @"UPDATE user_accounts account
              JOIN (SELECT Username FROM user_accounts WHERE Username IS NOT NULL
                    GROUP BY Username HAVING COUNT(*) > 1) duplicates
                ON duplicates.Username = account.Username
              SET account.Username = CONCAT('user', account.Id)",
            connection))
        {
            duplicateCommand.ExecuteNonQuery();
        }

        using (var fallbackCommand = new MySqlCommand(
            "UPDATE user_accounts SET Username = CONCAT('user', Id) WHERE Username IS NULL OR Username = ''",
            connection))
        {
            fallbackCommand.ExecuteNonQuery();
        }

        using (var alterCommand = new MySqlCommand(
            "ALTER TABLE user_accounts MODIFY Username VARCHAR(50) NOT NULL, MODIFY Email VARCHAR(254) NULL",
            connection))
        {
            alterCommand.ExecuteNonQuery();
        }

        using var indexCheckCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.statistics
              WHERE table_schema = DATABASE() AND table_name = 'user_accounts'
              AND index_name = 'UX_user_accounts_Username'",
            connection);
        if (Convert.ToInt32(indexCheckCommand.ExecuteScalar()) == 0)
        {
            using var indexCommand = new MySqlCommand(
                "CREATE UNIQUE INDEX UX_user_accounts_Username ON user_accounts (Username)", connection);
            indexCommand.ExecuteNonQuery();
        }
    }

    private static void EnsureReservationCustomerColumn(MySqlConnection connection)
    {
        using var checkCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.columns
              WHERE table_schema = DATABASE() AND table_name = 'reservations' AND column_name = 'CustomerId'",
            connection);
        if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
        {
            using var alterCommand = new MySqlCommand(
                "ALTER TABLE reservations ADD COLUMN CustomerId INT NULL AFTER Reference", connection);
            alterCommand.ExecuteNonQuery();
        }
    }

    private static void EnsureReservationCustomerForeignKey(MySqlConnection connection)
    {
        using var checkCommand = new MySqlCommand(
            @"SELECT COUNT(*) FROM information_schema.table_constraints
              WHERE constraint_schema = DATABASE() AND table_name = 'reservations'
              AND constraint_name = 'FK_reservations_user_accounts'",
            connection);
        if (Convert.ToInt32(checkCommand.ExecuteScalar()) == 0)
        {
            using var alterCommand = new MySqlCommand(
                @"ALTER TABLE reservations ADD CONSTRAINT FK_reservations_user_accounts
                  FOREIGN KEY (CustomerId) REFERENCES user_accounts(Id)", connection);
            alterCommand.ExecuteNonQuery();
        }
    }
}
