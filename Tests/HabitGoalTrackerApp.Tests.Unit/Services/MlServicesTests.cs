using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.ML;
using HabitGoalTrackerApp.Tests.Unit.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class MlServicesTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly DemoDataSeeder _seeder;
    private readonly HabitRiskPredictionService _riskService;
    private readonly GoalForecastService _forecastService;

    public MlServicesTests()
    {
        _context = DbContextHelper.CreateInMemoryContext();

        var store = new UserStore<ApplicationUser>(_context);
        var options = Options.Create(new IdentityOptions
        {
            Password = { RequireDigit = true, RequireLowercase = true, RequireUppercase = true, RequireNonAlphanumeric = false, RequiredLength = 6 },
            User = { RequireUniqueEmail = true }
        });
        var passwordHasher = new PasswordHasher<ApplicationUser>();
        var userValidators = new IUserValidator<ApplicationUser>[] { new UserValidator<ApplicationUser>() };
        var pwdValidators = new IPasswordValidator<ApplicationUser>[] { new PasswordValidator<ApplicationUser>() };

        _userManager = new UserManager<ApplicationUser>(
            store, options, passwordHasher, userValidators, pwdValidators,
            new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
            Mock.Of<IServiceProvider>(), NullLogger<UserManager<ApplicationUser>>.Instance);

        _seeder = new DemoDataSeeder(_context, _userManager, TimeProvider.System, NullLogger<DemoDataSeeder>.Instance);
        _riskService = new HabitRiskPredictionService(
            _context,
            new MemoryCache(new MemoryCacheOptions()),
            TimeProvider.System,
            NullLogger<HabitRiskPredictionService>.Instance);
        _forecastService = new GoalForecastService(TimeProvider.System, NullLogger<GoalForecastService>.Instance);
    }

    [Fact]
    public async Task DemoDataSeeder_IsIdempotent_SeedsRichCorrelatedDataset()
    {
        var user1 = await _seeder.EnsureDemoUserSeededAsync();
        var user2 = await _seeder.EnsureDemoUserSeededAsync();

        user2.Id.Should().Be(user1.Id);
        (await _context.Habits.CountAsync(h => h.UserId == user1.Id)).Should().Be(6);
        (await _context.Goals.CountAsync(g => g.UserId == user1.Id)).Should().Be(4);
        (await _context.JournalEntries.CountAsync(j => j.UserId == user1.Id)).Should().BeGreaterOrEqualTo(25);
    }

    [Fact]
    public async Task HabitRiskPredictionService_WithDemoDataset_TrainsPersonalizedModelWithValidAuc()
    {
        var demoUser = await _seeder.EnsureDemoUserSeededAsync();

        var report = await _riskService.GetTodayRiskReportAsync(demoUser.Id);

        report.Telemetry.UsedFallbackBaseline.Should().BeFalse();
        report.Telemetry.TrainingSampleCount.Should().BeGreaterOrEqualTo(100);
        report.Telemetry.Auc.Should().BeGreaterOrEqualTo(0.65);
        report.Telemetry.TopFeatures.Should().NotBeEmpty();
        report.Predictions.Should().NotBeEmpty();
        report.Predictions.Should().OnlyContain(p =>
            p.SkipRiskPercentage >= 1 && p.SkipRiskPercentage <= 99 &&
            !string.IsNullOrWhiteSpace(p.TopReason));
    }

    [Fact]
    public async Task HabitRiskPredictionService_WithNewUser_UsesBaselineFallback()
    {
        var user = TestDataBuilder.CreateUser("new-user-ml", "newml@example.com");
        _context.Users.Add(user);
        _context.Habits.Add(TestDataBuilder.CreateHabit(user.Id, "Daily Walk"));
        await _context.SaveChangesAsync();

        var report = await _riskService.GetTodayRiskReportAsync(user.Id);

        report.Telemetry.UsedFallbackBaseline.Should().BeTrue();
        report.Predictions.Should().ContainSingle();
        report.Predictions[0].IsFallbackBaseline.Should().BeTrue();
        report.Predictions[0].SkipRiskPercentage.Should().BeInRange(1, 99);
    }

    [Fact]
    public void GoalForecastService_With30DayHistory_UsesMlNetSsaAndReturnsOrderedBounds()
    {
        var today = DateTime.UtcNow.Date;
        var goal = new Goal
        {
            Id = 1,
            Title = "Run 100 km",
            TargetValue = 100,
            CurrentValue = 50,
            Unit = "km",
            Category = GoalCategory.Fitness,
            CreatedAt = today.AddDays(-30),
            TargetDate = today.AddDays(35),
            ProgressEntries = Enumerable.Range(1, 15)
                .Select(i => new GoalProgress
                {
                    Value = 3.3m,
                    CreatedAt = today.AddDays(-(i * 2))
                })
                .ToList()
        };

        var forecast = _forecastService.ForecastGoal(goal);

        forecast.Method.Should().Be("ML.NET SSA Time-Series");
        forecast.ProjectedCompletionDate.Should().NotBeNull();
        forecast.OptimisticCompletionDate.Should().NotBeNull();
        forecast.PessimisticCompletionDate.Should().NotBeNull();
        forecast.OptimisticCompletionDate!.Value.Should().BeOnOrBefore(forecast.ProjectedCompletionDate!.Value);
        forecast.ProjectedCompletionDate!.Value.Should().BeOnOrBefore(forecast.PessimisticCompletionDate!.Value);
    }

    [Fact]
    public void GoalForecastService_WithSparseHistory_FallsBackToVelocityTrend()
    {
        var today = DateTime.UtcNow.Date;
        var goal = new Goal
        {
            Id = 2,
            Title = "Read 5 books",
            TargetValue = 5,
            CurrentValue = 1,
            Unit = "books",
            CreatedAt = today.AddDays(-5),
            ProgressEntries =
            [
                new GoalProgress { Value = 0.5m, CreatedAt = today.AddDays(-3) },
                new GoalProgress { Value = 0.5m, CreatedAt = today.AddDays(-1) }
            ]
        };

        var forecast = _forecastService.ForecastGoal(goal);

        forecast.Method.Should().Be("Velocity Trend");
        forecast.ProjectedCompletionDate.Should().NotBeNull();
    }

    [Fact]
    public void GoalForecastService_CompletedGoal_ReturnsCompletedStatus()
    {
        var goal = new Goal
        {
            Id = 3,
            Title = "Cert",
            TargetValue = 100,
            CurrentValue = 100,
            CompletedAt = DateTime.UtcNow.Date
        };

        var forecast = _forecastService.ForecastGoal(goal);

        forecast.PaceStatus.Should().Be("Completed");
        forecast.Method.Should().Be("Completed");
    }

    public void Dispose()
    {
        _userManager.Dispose();
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }
}
