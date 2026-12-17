using Microsoft.AspNetCore.Authentication.Cookies;
using Reserdine.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddUserSecrets<Program>(optional: true);
builder.Services.AddControllersWithViews();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ReserDine.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection is missing.");

DatabaseSetup.CreateTables(connectionString);
var bootstrapUsername = builder.Configuration["BootstrapAdmin:Username"];
if (string.IsNullOrWhiteSpace(bootstrapUsername))
{
    var legacyBootstrapEmail = builder.Configuration["BootstrapAdmin:Email"];
    if (!string.IsNullOrWhiteSpace(legacyBootstrapEmail))
        bootstrapUsername = legacyBootstrapEmail.Split('@', 2)[0];
}
var bootstrapPassword = builder.Configuration["BootstrapAdmin:Password"];
var hasBootstrapUsername = !string.IsNullOrWhiteSpace(bootstrapUsername);
var hasBootstrapPassword = !string.IsNullOrWhiteSpace(bootstrapPassword);
var hasBootstrapAdmin = hasBootstrapUsername && hasBootstrapPassword;
var hasPartialBootstrapAdmin = hasBootstrapUsername != hasBootstrapPassword;
if (!string.IsNullOrWhiteSpace(bootstrapUsername) && !string.IsNullOrWhiteSpace(bootstrapPassword))
{
    if (bootstrapPassword.Length < 8 || bootstrapPassword.Length > 128)
        throw new InvalidOperationException("BootstrapAdmin:Password must be between 8 and 128 characters.");
    DatabaseSetup.EnsureBootstrapSuperAdmin(connectionString, bootstrapUsername, bootstrapPassword);
}
var bootstrapRestaurantAdminUsername = builder.Configuration["BootstrapRestaurantAdmin:Username"];
var bootstrapRestaurantId = builder.Configuration["BootstrapRestaurantAdmin:RestaurantId"];
var hasBootstrapRestaurantUsername = !string.IsNullOrWhiteSpace(bootstrapRestaurantAdminUsername);
var hasBootstrapRestaurantId = !string.IsNullOrWhiteSpace(bootstrapRestaurantId);
var hasBootstrapRestaurantAdmin = hasBootstrapRestaurantUsername && hasBootstrapRestaurantId;
var hasPartialBootstrapRestaurantAdmin = hasBootstrapRestaurantUsername != hasBootstrapRestaurantId;
string? bootstrapRestaurantAdminWarning = null;
if (!string.IsNullOrWhiteSpace(bootstrapRestaurantAdminUsername) &&
    !string.IsNullOrWhiteSpace(bootstrapRestaurantId))
{
    bootstrapRestaurantAdminWarning = DatabaseSetup.EnsureBootstrapRestaurantAdmin(
        connectionString,
        bootstrapRestaurantAdminUsername,
        bootstrapRestaurantId);
}

var app = builder.Build();
if (hasPartialBootstrapAdmin)
    app.Logger.LogWarning("Bootstrap Super Admin setup is incomplete. Configure both BootstrapAdmin:Username and BootstrapAdmin:Password to enable admin management.");
else if (!hasBootstrapAdmin)
    app.Logger.LogWarning("No bootstrap Super Admin is configured. Add BootstrapAdmin:Username and BootstrapAdmin:Password to create one.");
if (hasPartialBootstrapRestaurantAdmin)
    app.Logger.LogWarning("Bootstrap restaurant admin setup is incomplete. Configure both BootstrapRestaurantAdmin:Username and BootstrapRestaurantAdmin:RestaurantId.");
else if (bootstrapRestaurantAdminWarning is not null)
    app.Logger.LogWarning("{BootstrapRestaurantAdminWarning}", bootstrapRestaurantAdminWarning);
else if (hasBootstrapRestaurantAdmin)
    app.Logger.LogInformation("Bootstrap restaurant admin account is ready.");

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
