using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Tests.Unit.Helpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class HabitServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly HabitService _habitService;
    private readonly Mock<IGoalService> _mockGoalService;
    private readonly string _userId = "test-user-id";

    public HabitServiceTests()
    {
        _context = DbContextHelper.CreateInMemoryContext();
        _mockGoalService = new Mock<IGoalService>();
        _mockGoalService.Setup(g => g.GetActiveGoalsSummaryAsync(It.IsAny<string>()))
            .ReturnsAsync([]);

        _habitService = new HabitService(
            _context,
            _mockGoalService.Object,
            NullLogger<HabitService>.Instance,
            TimeProvider.System,
            new MemoryCache(new MemoryCacheOptions()));

        var user = TestDataBuilder.CreateUser(_userId);
        _context.Users.Add(user);
        _context.SaveChanges();
    }

    [Fact]
    public async Task CreateHabitAsync_ShouldCreateHabit()
    {
        var viewModel = new CreateHabitViewModel
        {
            Title = "Morning Exercise",
            Description = "Daily morning routine",
            RepeatType = RepeatType.Daily
        };

        var result = await _habitService.CreateHabitAsync(viewModel, _userId);

        result.Should().NotBeNull();
        result.Id.Should().BeGreaterThan(0);
        result.Title.Should().Be("Morning Exercise");
        result.UserId.Should().Be(_userId);
    }

    [Fact]
    public async Task ToggleHabitStatusAsync_ShouldPreserveRepeatTypeAndCustomDays()
    {
        var viewModel = new CreateHabitViewModel
        {
            Title = "Custom Gym",
            RepeatType = RepeatType.Custom,
            CustomDays = [1, 3, 5]
        };
        var habit = await _habitService.CreateHabitAsync(viewModel, _userId);

        var paused = await _habitService.ToggleHabitStatusAsync(habit.Id, false, _userId);
        var updated = await _habitService.GetHabitByIdAsync(habit.Id, _userId);

        paused.Should().BeTrue();
        updated.Should().NotBeNull();
        updated!.IsActive.Should().BeFalse();
        updated.RepeatType.Should().Be(RepeatType.Custom);
        updated.CustomDays.Should().Be("[1,3,5]");
    }

    [Fact]
    public async Task MarkAndUnmarkHabitCompleteAsync_ShouldToggleConsistentlyWithUtcDates()
    {
        var habit = await _habitService.CreateHabitAsync(new CreateHabitViewModel { Title = "Read" }, _userId);
        var targetDate = new DateTime(2026, 6, 10);

        (await _habitService.MarkHabitCompleteAsync(habit.Id, _userId, targetDate)).Should().BeTrue();
        var afterMark = await _habitService.GetHabitByIdAsync(habit.Id, _userId);
        afterMark!.Completions.Should().ContainSingle();

        (await _habitService.UnmarkHabitCompleteAsync(habit.Id, _userId, targetDate)).Should().BeTrue();
        var afterUnmark = await _habitService.GetHabitByIdAsync(habit.Id, _userId);
        afterUnmark!.Completions.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteHabitAsync_ShouldRemoveHabit()
    {
        var viewModel = new CreateHabitViewModel { Title = "Test Habit", RepeatType = RepeatType.Daily };
        var habit = await _habitService.CreateHabitAsync(viewModel, _userId);

        var result = await _habitService.DeleteHabitAsync(habit.Id, _userId);

        result.Should().BeTrue();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }
}
