using FluentAssertions;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Implementation;

namespace HabitGoalTrackerApp.Tests.Unit.Services;

public class StreakCalculatorTests
{
    [Fact]
    public void CalculateHabitStreak_Daily_CountsConsecutiveDays()
    {
        var today = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc);
        var habit = new Habit
        {
            RepeatType = RepeatType.Daily,
            CreatedAt = today.AddDays(-10),
            Completions =
            [
                new HabitCompletion { CompletedDate = today },
                new HabitCompletion { CompletedDate = today.AddDays(-1) },
                new HabitCompletion { CompletedDate = today.AddDays(-2) }
            ]
        };

        StreakCalculator.CalculateHabitStreak(habit, today).Should().Be(3);
    }

    [Fact]
    public void CalculateHabitStreak_Daily_AllowsGraceWhenTodayNotCompletedYet()
    {
        var today = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc);
        var habit = new Habit
        {
            RepeatType = RepeatType.Daily,
            CreatedAt = today.AddDays(-10),
            Completions =
            [
                new HabitCompletion { CompletedDate = today.AddDays(-1) },
                new HabitCompletion { CompletedDate = today.AddDays(-2) }
            ]
        };

        StreakCalculator.CalculateHabitStreak(habit, today).Should().Be(2);
    }

    [Fact]
    public void CalculateHabitStreak_Weekdays_PreservesStreakAcrossWeekend()
    {
        // Monday June 8, 2026
        var monday = new DateTime(2026, 6, 8, 0, 0, 0, DateTimeKind.Utc);
        var friday = new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc);
        var thursday = new DateTime(2026, 6, 4, 0, 0, 0, DateTimeKind.Utc);
        var wednesday = new DateTime(2026, 6, 3, 0, 0, 0, DateTimeKind.Utc);

        var habit = new Habit
        {
            RepeatType = RepeatType.Weekdays,
            CreatedAt = wednesday.AddDays(-7),
            Completions =
            [
                new HabitCompletion { CompletedDate = wednesday },
                new HabitCompletion { CompletedDate = thursday },
                new HabitCompletion { CompletedDate = friday }
            ]
        };

        // Monday morning (before completing today) must still show 3-day streak!
        StreakCalculator.CalculateHabitStreak(habit, monday).Should().Be(3);
    }

    [Fact]
    public void CalculateHabitStreak_CustomWithNoScheduledDays_DoesNotInfiniteLoop()
    {
        var today = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc);
        var habit = new Habit
        {
            RepeatType = RepeatType.Custom,
            CustomDays = "[]",
            CreatedAt = today.AddDays(-30),
            Completions = [new HabitCompletion { CompletedDate = today.AddDays(-1) }]
        };

        StreakCalculator.CalculateHabitStreak(habit, today).Should().Be(0);
    }

    [Fact]
    public void CalculateOverallCurrentStreak_CustomWithNoScheduledDays_DoesNotInfiniteLoop()
    {
        var today = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc);
        var habits = new List<Habit>
        {
            new()
            {
                Id = 1,
                IsActive = true,
                RepeatType = RepeatType.Custom,
                CustomDays = null,
                CreatedAt = today.AddDays(-30),
                Completions = []
            }
        };

        StreakCalculator.CalculateOverallCurrentStreak(habits, today).Should().Be(0);
    }

    [Fact]
    public void CalculateOverallCurrentStreak_Requires80PercentCompletion()
    {
        var today = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc);
        var habit1 = new Habit
        {
            Id = 1,
            IsActive = true,
            RepeatType = RepeatType.Daily,
            CreatedAt = today.AddDays(-10),
            Completions =
            [
                new HabitCompletion { CompletedDate = today },
                new HabitCompletion { CompletedDate = today.AddDays(-1) }
            ]
        };
        var habit2 = new Habit
        {
            Id = 2,
            IsActive = true,
            RepeatType = RepeatType.Daily,
            CreatedAt = today.AddDays(-10),
            Completions =
            [
                new HabitCompletion { CompletedDate = today },
                new HabitCompletion { CompletedDate = today.AddDays(-1) }
            ]
        };

        StreakCalculator.CalculateOverallCurrentStreak([habit1, habit2], today).Should().Be(2);
    }
}
