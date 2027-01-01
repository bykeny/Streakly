using HabitGoalTrackerApp.Models;

namespace HabitGoalTrackerApp.Services.Implementation;

public static class StreakCalculator
{
    private const int MaxLookbackDays = 3650;
    private const int MaxConsecutiveUnscheduledDays = 7;

    /// <summary>
    /// Returns the user's current local date as a UTC-kind midnight DateTime,
    /// falling back to UTC if the timezone identifier is missing or invalid.
    /// </summary>
    public static DateTime GetUserLocalToday(TimeProvider timeProvider, string? timeZoneId = null)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
                var localDate = TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz).Date;
                return DateTime.SpecifyKind(localDate, DateTimeKind.Utc);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Fall back to UTC if the stored timezone ID is invalid on the host OS.
            }
        }

        return DateTime.SpecifyKind(utcNow.Date, DateTimeKind.Utc);
    }

    /// <summary>
    /// Calculates the current active streak for a single habit, respecting its RepeatType
    /// and guaranteeing termination even for Custom habits with no scheduled days.
    /// </summary>
    public static int CalculateHabitStreak(Habit habit, DateTime referenceDate)
    {
        if (habit.Completions == null || habit.Completions.Count == 0)
        {
            return 0;
        }

        var completedDates = habit.Completions
            .Select(c => c.CompletedDate.Date)
            .ToHashSet();

        var today = referenceDate.Date;
        var earliestAllowed = habit.CreatedAt.Date.AddDays(-1);
        var minCompletionDate = completedDates.Min();
        if (minCompletionDate < earliestAllowed)
        {
            earliestAllowed = minCompletionDate;
        }

        var cursor = today;
        var unscheduledInRow = 0;

        // If today is scheduled and not yet completed, allow grace by stepping back
        // to the most recent prior scheduled day.
        if (habit.IsScheduledForDate(cursor) && !completedDates.Contains(cursor))
        {
            cursor = cursor.AddDays(-1);
        }

        var streak = 0;
        var daysWalked = 0;

        while (cursor >= earliestAllowed && daysWalked < MaxLookbackDays)
        {
            daysWalked++;

            if (!habit.IsScheduledForDate(cursor))
            {
                unscheduledInRow++;
                if (unscheduledInRow >= MaxConsecutiveUnscheduledDays)
                {
                    break;
                }

                cursor = cursor.AddDays(-1);
                continue;
            }

            unscheduledInRow = 0;

            if (completedDates.Contains(cursor))
            {
                streak++;
                cursor = cursor.AddDays(-1);
            }
            else
            {
                break;
            }
        }

        return streak;
    }

    /// <summary>
    /// Calculates the longest streak ever achieved for a single habit, respecting RepeatType.
    /// </summary>
    public static int CalculateLongestHabitStreak(Habit habit)
    {
        if (habit.Completions == null || habit.Completions.Count == 0)
        {
            return 0;
        }

        var completedDates = habit.Completions
            .Select(c => c.CompletedDate.Date)
            .ToHashSet();

        var startDate = completedDates.Min();
        var endDate = completedDates.Max();

        // Guard against extreme spans
        if ((endDate - startDate).TotalDays > MaxLookbackDays)
        {
            startDate = endDate.AddDays(-MaxLookbackDays);
        }

        var longest = 0;
        var current = 0;
        var unscheduledInRow = 0;

        for (var date = startDate; date <= endDate; date = date.AddDays(1))
        {
            if (!habit.IsScheduledForDate(date))
            {
                unscheduledInRow++;
                if (unscheduledInRow >= MaxConsecutiveUnscheduledDays)
                {
                    current = 0;
                }
                continue;
            }

            unscheduledInRow = 0;

            if (completedDates.Contains(date))
            {
                current++;
                if (current > longest)
                {
                    longest = current;
                }
            }
            else
            {
                current = 0;
            }
        }

        return longest;
    }

    /// <summary>
    /// Calculates the overall current streak across active habits (days with >= 80% of scheduled habits completed).
    /// Includes a safe lookback bound to guarantee termination even if no habits are scheduled.
    /// </summary>
    public static int CalculateOverallCurrentStreak(IEnumerable<Habit> activeHabits, DateTime referenceDate)
    {
        var habits = activeHabits.Where(h => h.IsActive).ToList();
        if (habits.Count == 0)
        {
            return 0;
        }

        var completionLookup = habits.ToDictionary(
            h => h.Id,
            h => h.Completions.Select(c => c.CompletedDate.Date).ToHashSet());

        var earliestAllowed = habits.Min(h => h.CreatedAt.Date).AddDays(-1);
        var minCompletion = habits
            .SelectMany(h => h.Completions)
            .Select(c => (DateTime?)c.CompletedDate.Date)
            .Min();

        if (minCompletion.HasValue && minCompletion.Value < earliestAllowed)
        {
            earliestAllowed = minCompletion.Value;
        }

        var cursor = referenceDate.Date;
        var daysWalked = 0;
        var unscheduledInRow = 0;
        var streak = 0;
        var checkedToday = true;

        while (cursor >= earliestAllowed && daysWalked < MaxLookbackDays)
        {
            daysWalked++;

            var scheduled = habits.Where(h => h.IsScheduledForDate(cursor)).ToList();
            if (scheduled.Count == 0)
            {
                unscheduledInRow++;
                if (unscheduledInRow >= MaxConsecutiveUnscheduledDays)
                {
                    break;
                }

                cursor = cursor.AddDays(-1);
                checkedToday = false;
                continue;
            }

            unscheduledInRow = 0;
            var completedCount = scheduled.Count(h => completionLookup[h.Id].Contains(cursor));
            var completionRate = (decimal)completedCount / scheduled.Count;

            if (completionRate >= 0.8m)
            {
                streak++;
                cursor = cursor.AddDays(-1);
                checkedToday = false;
            }
            else if (checkedToday)
            {
                // Allow grace for today since the day may not be finished yet.
                checkedToday = false;
                cursor = cursor.AddDays(-1);
            }
            else
            {
                break;
            }
        }

        return streak;
    }

    /// <summary>
    /// Calculates the longest overall streak (>= 80% of scheduled habits completed) within a date range.
    /// </summary>
    public static int CalculateOverallLongestStreak(IEnumerable<Habit> activeHabits, DateTime startDate, DateTime endDate)
    {
        var habits = activeHabits.Where(h => h.IsActive).ToList();
        if (habits.Count == 0 || endDate.Date < startDate.Date)
        {
            return 0;
        }

        var start = startDate.Date;
        var end = endDate.Date;
        if ((end - start).TotalDays > MaxLookbackDays)
        {
            start = end.AddDays(-MaxLookbackDays);
        }

        var completionLookup = habits.ToDictionary(
            h => h.Id,
            h => h.Completions.Select(c => c.CompletedDate.Date).ToHashSet());

        var longest = 0;
        var current = 0;

        for (var date = start; date <= end; date = date.AddDays(1))
        {
            var scheduled = habits.Where(h => h.IsScheduledForDate(date)).ToList();
            if (scheduled.Count == 0)
            {
                continue;
            }

            var completedCount = scheduled.Count(h => completionLookup[h.Id].Contains(date));
            var completionRate = (decimal)completedCount / scheduled.Count;

            if (completionRate >= 0.8m)
            {
                current++;
                if (current > longest)
                {
                    longest = current;
                }
            }
            else
            {
                current = 0;
            }
        }

        return longest;
    }

    public static DateTime NormalizeUtcDate(DateTime date)
    {
        return DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
    }
}
