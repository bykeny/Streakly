using FluentAssertions;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Tests.Unit.Helpers;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class GoalServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly GoalService _goalService;
    private readonly string _userId = "test-user-id";

    public GoalServiceTests()
    {
        _context = DbContextHelper.CreateInMemoryContext();
        _goalService = new GoalService(_context);

        var user = TestDataBuilder.CreateUser(_userId);
        _context.Users.Add(user);
        _context.SaveChanges();
    }

    [Fact]
    public async Task CreateGoalAsync_ShouldCreateGoal()
    {
        var viewModel = new CreateGoalViewModel
        {
            Title = "Read 10 Books",
            Description = "Read 10 books this year",
            TargetValue = 10,
            TargetDate = DateTime.UtcNow.AddMonths(6),
            Category = GoalCategory.Personal
        };

        var result = await _goalService.CreateGoalAsync(viewModel, _userId);

        result.Should().NotBeNull();
        result.Id.Should().BeGreaterThan(0);
        result.Title.Should().Be("Read 10 Books");
        result.TargetValue.Should().Be(10);
        result.CurrentValue.Should().Be(0);
    }

    [Fact]
    public async Task UpdateGoalAsync_ShouldReconcileCompletedAtWhenTargetChanges()
    {
        var goal = await _goalService.CreateGoalAsync(new CreateGoalViewModel
        {
            Title = "Save Money",
            TargetValue = 1000,
            CurrentValue = 500
        }, _userId);

        goal.CompletedAt.Should().BeNull();

        // Lower target below current value -> should mark completed
        await _goalService.UpdateGoalAsync(goal.Id, new EditGoalViewModel
        {
            Id = goal.Id,
            Title = "Save Money",
            TargetValue = 400
        }, _userId);

        var completedGoal = await _goalService.GetGoalByIdAsync(goal.Id, _userId);
        completedGoal!.CompletedAt.Should().NotBeNull();

        // Raise target above current value -> should clear CompletedAt
        await _goalService.UpdateGoalAsync(goal.Id, new EditGoalViewModel
        {
            Id = goal.Id,
            Title = "Save Money",
            TargetValue = 2000
        }, _userId);

        var reopenedGoal = await _goalService.GetGoalByIdAsync(goal.Id, _userId);
        reopenedGoal!.CompletedAt.Should().BeNull();
    }

    [Fact]
    public async Task GetGoalStatisticsAsync_OverdueGoal_ShouldNotProjectBelowCurrentValue()
    {
        var goal = await _goalService.CreateGoalAsync(new CreateGoalViewModel
        {
            Title = "Overdue Goal",
            TargetValue = 100,
            CurrentValue = 0,
            TargetDate = DateTime.UtcNow.AddDays(-10)
        }, _userId);

        await _goalService.AddProgressAsync(goal.Id, new AddProgressViewModel { Value = 30 }, _userId);

        var stats = await _goalService.GetGoalStatisticsAsync(goal.Id, _userId);
        stats.ProjectedCompletionValue.Should().BeGreaterOrEqualTo(30);
    }

    [Fact]
    public async Task DeleteGoalAsync_ShouldRemoveGoal()
    {
        var viewModel = new CreateGoalViewModel
        {
            Title = "Test Goal",
            TargetValue = 100,
            TargetDate = DateTime.UtcNow.AddDays(30),
            Category = GoalCategory.Personal
        };
        var goal = await _goalService.CreateGoalAsync(viewModel, _userId);

        var result = await _goalService.DeleteGoalAsync(goal.Id, _userId);

        result.Should().BeTrue();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }
}
