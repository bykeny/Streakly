using System.Security.Claims;
using System.Threading.RateLimiting;
using HabitGoalTrackerApp.Authentication;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Endpoints;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Background;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Pgvector.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

// Database configuration:
// - If DATABASE_URL environment variable is set, use PostgreSQL with that connection string (key-value or URI)
// - Else if Aspire injected ConnectionStrings:streakly, use PostgreSQL
// - Otherwise, in Production environment, use in-memory database (for quick testing without PostgreSQL)
// - In Development, use the connection string from appsettings.json
var databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL");
var aspireConn = builder.Configuration.GetConnectionString("streakly");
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
else if (!string.IsNullOrWhiteSpace(aspireConn))
{
    var normalized = PostgresConnectionStringHelper.Normalize(aspireConn);
    Console.WriteLine("Using PostgreSQL database (Aspire ConnectionStrings:streakly)");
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
builder.Services.AddHttpContextAccessor();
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
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, ct) =>
    {
        document.Info.Title = "Streakly";
        document.Info.Version = "v1";
        document.Info.Description = "REST API for habits, measurable goals, ML.NET skip-risk & SSA forecasts, pgvector semantic journal search, and AI coaching.";
        return Task.CompletedTask;
    });
});

// Register Personal Access Token authentication scheme alongside Identity cookies
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(PatAuthenticationHandler.SchemeName, _ => { });

// Authorization policies for REST API v1 and MCP Server
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("ApiAccess", policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme, PatAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser())
    .AddPolicy("ApiWrite", policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme, PatAuthenticationHandler.SchemeName)
        .RequireAssertion(ctx =>
            ctx.User.Identity?.IsAuthenticated == true &&
            (ctx.User.Identity.AuthenticationType != PatAuthenticationHandler.SchemeName ||
             ctx.User.HasClaim("scope", "write"))))
    .AddPolicy("McpAccess", policy => policy
        .AddAuthenticationSchemes(PatAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser()
        .RequireClaim("scope", "mcp"));

// Rate limiting for expensive AI / semantic search / MCP endpoints
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("ai-endpoints", httpContext =>
    {
        var partitionKey = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetSlidingWindowLimiter(partitionKey, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 4,
            QueueLimit = 0
        });
    });
});

// Register Streakly MCP Server over Streamable HTTP
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly()
    .WithPromptsFromAssembly();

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
builder.Services.AddScoped<IApiTokenService, ApiTokenService>();
builder.Services.AddScoped<INotificationDispatchService, NotificationDispatchService>();
builder.Services.AddHostedService<NotificationSchedulerService>();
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
app.UseRateLimiter();

// Serve static files directly from wwwroot (reliable in both Development and Production runs)
app.UseStaticFiles();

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
    pattern: "{controller=Home}/{action=Index}/{id?}");

// Enable attribute routing
app.MapControllers();

// OpenAPI + Scalar interactive documentation + Minimal API v1
app.MapOpenApi();
app.MapScalarApiReference(options => options.WithTitle("Streakly | v1"));
app.MapStreaklyApiV1();

// Streakly MCP Server endpoint (Streamable HTTP, PAT-authenticated)
app.MapMcp("/mcp")
    .RequireAuthorization("McpAccess")
    .RequireRateLimiting("ai-endpoints");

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
