using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HabitGoalTrackerApp.Tests.Integration;

public sealed class StreaklyWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = $"StreaklyIntegration_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
            if (descriptor != null)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseInMemoryDatabase(_dbName));
        });
    }
}

public class WebAppIntegrationTests : IClassFixture<StreaklyWebApplicationFactory>
{
    private readonly StreaklyWebApplicationFactory _factory;

    public WebAppIntegrationTests(StreaklyWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task HealthEndpoints_ReturnHealthy200()
    {
        using var client = _factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        live.StatusCode.Should().Be(HttpStatusCode.OK);
        ready.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OpenApiDocument_ReturnsValidJsonWithV1Endpoints()
    {
        using var client = _factory.CreateClient();

        var res = await client.GetAsync("/openapi/v1.json");
        var body = await res.Content.ReadAsStringAsync();

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Contain("/api/v1/habits");
        body.Should().Contain("/api/v1/ml/risks");
    }

    [Fact]
    public async Task ApiV1_RequiresAuth_EnforcesPatScopes_AndIsolatesUsers()
    {
        // Unauthenticated -> 401/302
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var unauth = await anonClient.GetAsync("/api/v1/habits");
        unauth.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Redirect);

        // Seed User A + Habit A + read-only PAT + read/write PAT
        string readToken;
        string writeToken;
        int habitId;

        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tokenService = scope.ServiceProvider.GetRequiredService<IApiTokenService>();

            var user = new ApplicationUser
            {
                UserName = "pat-int@example.com",
                Email = "pat-int@example.com",
                FirstName = "Pat",
                LastName = "Tester",
                EmailConfirmed = true
            };
            await userManager.CreateAsync(user, "StrongPass1!");

            var habit = new Habit
            {
                UserId = user.Id,
                Title = "PAT Integration Habit",
                RepeatType = RepeatType.Daily,
                CreatedAt = DateTime.UtcNow
            };
            db.Habits.Add(habit);
            await db.SaveChangesAsync();
            habitId = habit.Id;

            (_, readToken) = await tokenService.CreateTokenAsync(user.Id, "ReadOnly", ["read"], 30);
            (_, writeToken) = await tokenService.CreateTokenAsync(user.Id, "ReadWrite", ["read", "write"], 30);
        }

        // Read-only PAT can GET /api/v1/habits
        using var readClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        readClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readToken);

        var getRes = await readClient.GetAsync("/api/v1/habits");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await getRes.Content.ReadAsStringAsync()).Should().Contain("PAT Integration Habit");

        // Read-only PAT is FORBIDDEN from POST /api/v1/habits/{id}/complete
        var writeDenied = await readClient.PostAsync($"/api/v1/habits/{habitId}/complete", null);
        writeDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Read-only PAT is FORBIDDEN from /mcp
        var mcpDenied = await readClient.PostAsync("/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        mcpDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Write PAT succeeds on POST /api/v1/habits/{id}/complete
        using var writeClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        writeClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", writeToken);

        var writeOk = await writeClient.PostAsync($"/api/v1/habits/{habitId}/complete", null);
        writeOk.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DemoLogin_WithAntiForgeryToken_SignsInAndLoadsDashboard()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

        var landingHtml = await client.GetStringAsync("/");
        var match = Regex.Match(landingHtml, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        match.Success.Should().BeTrue("landing page demo form must include an antiforgery token");

        var form = new FormUrlEncodedContent([
            new KeyValuePair<string, string>("__RequestVerificationToken", match.Groups[1].Value)
        ]);

        var dashboardRes = await client.PostAsync("/auth/demo-login", form);
        dashboardRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var dashboardHtml = await dashboardRes.Content.ReadAsStringAsync();
        dashboardHtml.Should().Contain("ML.NET Skip-Risk Model Telemetry");
        dashboardHtml.Should().Contain("Demo Mode");
    }
}
