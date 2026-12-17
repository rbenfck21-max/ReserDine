# ReserDine

## Account setup

Customers create an account with a username, an 11-digit mobile number, a password, and matching password confirmation before requesting a reservation. The username is used as the account and reservation name. Restaurant admins sign in through the same sign-in screen; each admin is restricted to the restaurant assigned to their account.

Restaurant admins can update their restaurant's available table count from the host stand page. Setting it to zero marks the restaurant as fully booked and prevents new reservations; the public restaurant listing reflects the saved count.

Each active restaurant starts with 7 available tables. A reservation uses one table per 4 guests (rounded up), and availability is shared across booking dates and times. Customer cancellations and restaurant declines return the tables to availability. Walk-ins also use tables.

The Super Admin page has a **Reset all tables** action that restores active restaurants to 7 available tables without deleting or changing existing reservations.

Only Sample Café is active in the current setup. The other sample restaurants and their reservation history remain stored but are hidden from customer and admin listings.

The Super Admin Reservations page can permanently delete user reservations. Deleting a pending or confirmed reservation restores its reserved tables; deleting a cancelled or declined reservation does not change table availability.

On the first run, configure a Super Admin using local .NET user secrets (do not put these credentials in source control):

```powershell
dotnet user-secrets set "BootstrapAdmin:Username" "your-super-admin-username" --project .\Reserdine.csproj
dotnet user-secrets set "BootstrapAdmin:Password" "replace-with-a-unique-password" --project .\Reserdine.csproj
dotnet run --project .\Reserdine.csproj
```

The configured Super Admin account is created if it does not already exist. Sign in, open **Manage admins**, and create one restaurant admin account for each active restaurant (currently Sample Café). You can also assign an existing customer account as that restaurant's admin; its username and password stay the same. The user must sign out and sign in again after the role changes. A restaurant can only have one assigned admin. Admin accounts are not available through public customer registration. Usernames are unique and accept 3–30 letters, numbers, periods, underscores, or hyphens.

If only one bootstrap setting is configured, the app still starts but logs a warning and skips Super Admin creation. Set both the username and password to enable admin management.

To promote an existing customer account to a restaurant admin without changing its password, set the bootstrap username and restaurant ID in User Secrets:

```powershell
dotnet user-secrets set "BootstrapRestaurantAdmin:Username" "AdminPogi" --project .\Reserdine.csproj
dotnet user-secrets set "BootstrapRestaurantAdmin:RestaurantId" "cafe" --project .\Reserdine.csproj
```

Create the customer account first, then restart the app. It is promoted only if the restaurant has no admin; an unknown account or an already-assigned restaurant produces a warning without changing accounts.
