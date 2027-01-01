using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Mcp;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Background;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.ML;
using HabitGoalTrackerApp.Tests.Unit.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class Phase4ServicesTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly string _userA = "user-a";
    private readonly string _userB = "user-b";

    public Phase4ServicesTests()
    {
        _context = DbContextHelper.CreateInMemoryContext();
        _context.Users.AddRange(
            TestDataBuilder.CreateUser(_userA, "a@example.com"),
            TestDataBuilder.CreateUser(_userB, "b@example.com"));
        _context.SaveChanges();
    }

    [Fact]
    public async Task ApiTokenService_CreateValidateRevoke_HashesAndEnforcesLifecycle()
    {
        var service = new ApiTokenService(_context, TimeProvider.System);

        var (token, plaintext) = await service.CreateTokenAsync(_userA, "MCP Client", ["read", "mcp", "invalid"], 30);

        plaintext.Should().StartWith("stk_");
        token.TokenHash.Should().HaveLength(64);
        token.TokenHash.Should().NotBe(plaintext);
        token.GetScopes().Should().BeEquivalentTo(["mcp", "read"]);

        var validated = await service.ValidateTokenAsync(plaintext);
        validated.Should().NotBeNull();
        validated!.Value.User.Id.Should().Be(_userA);
        validated.Value.Scopes.Should().Contain("mcp");

        (await service.RevokeTokenAsync(token.Id, _userA)).Should().BeTrue();
        (await service.ValidateTokenAsync(plaintext)).Should().BeNull();
    }

    [Fact]
    public async Task StreaklyMcpTools_ScopesOperationsStrictlyToAuthenticatedUser()
    {
        var habitA = TestDataBuilder.CreateHabit(_userA, "User A Habit");
        var habitB = TestDataBuilder.CreateHabit(_userB, "User B Private Habit");
        _context.Habits.AddRange(habitA, habitB);
        await _context.SaveChangesAsync();

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, _userA),
                new Claim(ClaimTypes.Email, "a@example.com")
            ], "PersonalAccessToken"))
        };
        var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };

        var cache = new MemoryCache(new MemoryCacheOptions());
        var goalService = new GoalService(_context);
        var habitService = new HabitService(_context, goalService, NullLogger<HabitService>.Instance, TimeProvider.System, cache);
        var journalService = new JournalService(_context, TimeProvider.System, cache, Mock.Of<IJournalEmbeddingQueue>());
        var riskService = new HabitRiskPredictionService(_context, cache, TimeProvider.System, NullLogger<HabitRiskPredictionService>.Instance);
        var forecastService = new GoalForecastService(TimeProvider.System, NullLogger<GoalForecastService>.Instance);
        var searchService = new JournalSemanticSearchService(
            _context, new ServiceCollection().BuildServiceProvider(), Options.Create(new AiOptions()), NullLogger<JournalSemanticSearchService>.Instance);
        var insightsService = new InsightsService(
            _context, riskService, forecastService, cache,
            new AiStatusInfo(false, false, "None", null, null),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<InsightsService>.Instance,
            TimeProvider.System);

        var tools = new StreaklyMcpTools(
            httpAccessor, habitService, goalService, journalService, searchService,
            riskService, forecastService, insightsService, TimeProvider.System);

        var listJson = await tools.ListHabits();
        listJson.Should().Contain("User A Habit");
        listJson.Should().NotContain("User B Private Habit");

        var logJson = await tools.LogHabitCompletion(habitB.Id);
        using var doc = JsonDocument.Parse(logJson);
        doc.RootElement.GetProperty("success").GetBoolean().Should().BeFalse();
        (await _context.HabitCompletions.CountAsync(c => c.HabitId == habitB.Id)).Should().Be(0);
    }

    [Fact]
    public async Task NotificationDispatchService_RespectsTimeZoneAndDeduplicates()
    {
        // Sunday 2027-01-03 19:00 UTC -> triggers BOTH Daily Reminder (>=18:00) and Weekly Digest (Sunday >=09:00)
        var fixedUtc = new DateTimeOffset(2027, 1, 3, 19, 0, 0, TimeSpan.Zero);
        var fakeTime = new FixedTimeProvider(fixedUtc);

        _context.Habits.Add(TestDataBuilder.CreateHabit(_userA, "Evening Stretch"));
        await _context.SaveChangesAsync();

        var mockEmail = new Mock<IEmailSender>();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var riskService = new HabitRiskPredictionService(_context, cache, fakeTime, NullLogger<HabitRiskPredictionService>.Instance);
        var forecastService = new GoalForecastService(fakeTime, NullLogger<GoalForecastService>.Instance);
        var insightsService = new InsightsService(
            _context, riskService, forecastService, cache,
            new AiStatusInfo(false, false, "None", null, null),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<InsightsService>.Instance,
            fakeTime);

        var dispatcher = new NotificationDispatchService(
            _context, mockEmail.Object, riskService, insightsService, fakeTime, NullLogger<NotificationDispatchService>.Instance);

        var firstRun = await dispatcher.ProcessDueNotificationsAsync();
        firstRun.Should().Be(2); // 1 daily reminder + 1 weekly digest for user A

        var secondRun = await dispatcher.ProcessDueNotificationsAsync();
        secondRun.Should().Be(0); // Deduplicated!
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
