using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Pgvector.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Database configuration:
// - If DATABASE_URL environment variable is set, use PostgreSQL with that connection string (key-value or URI)
// - Otherwise, in Production environment, use in-memory database (for quick testing without PostgreSQL)
// - In Development, use the connection string from appsettings.json
var databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
var healthChecksBuilder = builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

if (!string.IsNullOrWhiteSpace(databaseUrl))
{
    var normalized = PostgresConnectionStringHelper.Normalize(databaseUrl);
    Console.WriteLine("Using PostgreSQL database (DATABASE_URL provided)");
    builder.Services.AddDbContext<ApplicationDbContext>(options =>
        options.UseNpgsql(normalized, o => o.UseVector()));
    healthChecksBuilder.AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
}
else if (builder.Environment.IsProduction())
{
    Console.WriteLine("WARNING: No DATABASE_URL provided. Using in-memory database (data will be lost on restart).");
    builder.Services.AddDbContext<ApplicationDbContext>(options =>
        options.UseInMemoryDatabase("HabitGoalTrackerInMemory"));
    healthChecksBuilder.AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
}
else
{
    var connectionString = builder.Configuration.GetConnectionString("HabitGoalConnection")
        ?? throw new InvalidOperationException("Connection string 'HabitGoalConnection' not found.");
    var normalized = PostgresConnectionStringHelper.Normalize(connectionString);
    Console.WriteLine("Using PostgreSQL database (from appsettings.json)");
    builder.Services.AddDbContext<ApplicationDbContext>(options =>
        options.UseNpgsql(normalized, o => o.UseVector()));
    healthChecksBuilder.AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
}

builder.Services.AddDatabaseDeveloperPageExceptionFilter();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddStreaklyAi(builder.Configuration);

// Configure Identity with custom options (no default UI)
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    // Sign-in settings
    options.SignIn.RequireConfirmedAccount = false;
    options.SignIn.RequireConfirmedEmail = true;

    // Password settings
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = true;
    options.Password.RequiredLength = 6;
    options.Password.RequiredUniqueChars = 1;

    // Lockout settings
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;

    // User settings
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

// Configure application cookie settings
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(30);
    options.LoginPath = "/auth/login";
    options.LogoutPath = "/auth/logout";
    options.AccessDeniedPath = "/auth/access-denied";
    options.SlidingExpiration = true;
});

builder.Services.AddControllersWithViews();

// Configure email settings
var emailSettings = builder.Configuration.GetSection("EmailSettings").Get<EmailSettings>() ?? new EmailSettings();
builder.Services.AddSingleton(emailSettings);

// Register email sender service
builder.Services.AddTransient<IEmailSender, EmailSender>();

// Register application services
builder.Services.AddScoped<IHabitService, HabitService>();
builder.Services.AddScoped<IGoalService, GoalService>();
builder.Services.AddScoped<ICalendarService, CalendarService>();
builder.Services.AddScoped<IJournalService, JournalService>();
builder.Services.AddScoped<IInsightsService, InsightsService>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<IHabitRiskPredictionService, HabitRiskPredictionService>();
builder.Services.AddScoped<IGoalForecastService, GoalForecastService>();
builder.Services.AddScoped<DemoDataSeeder>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// Serve dynamically uploaded files (e.g., profile images)
app.UseStaticFiles();

// Serve pre-built static assets with fingerprinting
app.MapStaticAssets();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

// Enable attribute routing
app.MapControllers();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    if (db.Database.IsInMemory())
    {
        db.Database.EnsureCreated();
    }
    else
    {
        db.Database.Migrate();
    }
}

app.Run();

// Make Program class accessible to integration tests
public partial class Program { }

public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly ApplicationDbContext _dbContext;

    public DatabaseHealthCheck(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext.Database.IsInMemory())
        {
            return HealthCheckResult.Healthy("In-memory database active.");
        }

        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL connection healthy.")
                : HealthCheckResult.Unhealthy("Unable to connect to PostgreSQL.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database health check failed.", ex);
        }
    }
}
