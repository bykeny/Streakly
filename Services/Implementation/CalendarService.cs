using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace HabitGoalTrackerApp.Services.Implementation
{
    public class CalendarService : ICalendarService
    {
        private const int MaxHeatmapDays = 366;
        private readonly ApplicationDbContext _context;
        private readonly TimeProvider _timeProvider;

        public CalendarService(ApplicationDbContext context, TimeProvider timeProvider)
        {
            _context = context;
            _timeProvider = timeProvider;
        }

        public async Task<CalendarViewModel> GetCalendarDataAsync(string userId, int year, int month)
        {
            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            if (year is < 1970 or > 2100) year = today.Year;
            if (month is < 1 or > 12) month = today.Month;

            var firstDayOfMonth = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
            var lastDayOfMonth = firstDayOfMonth.AddMonths(1).AddDays(-1);

            var firstDayOfCalendar = firstDayOfMonth.AddDays(-(int)firstDayOfMonth.DayOfWeek);
            var lastDayOfCalendar = firstDayOfCalendar.AddDays(41); // 6 weeks
            var lastDayOfCalendarExclusive = lastDayOfCalendar.AddDays(1);

            var habits = await _context.Habits
                .Where(h => h.UserId == userId)
                .Include(h => h.Completions.Where(c => c.CompletedDate >= firstDayOfCalendar && c.CompletedDate < lastDayOfCalendarExclusive))
                .ToListAsync();

            var goalProgress = await _context.GoalProgresses
                .Include(gp => gp.Goal)
                .Where(gp => gp.Goal.UserId == userId &&
                             gp.CreatedAt >= firstDayOfCalendar &&
                             gp.CreatedAt < lastDayOfCalendarExclusive)
                .ToListAsync();

            var weeks = new List<CalendarWeek>();
            var currentDate = firstDayOfCalendar;

            for (int week = 0; week < 6; week++)
            {
                var calendarWeek = new CalendarWeek();

                for (int day = 0; day < 7; day++)
                {
                    var calendarDay = BuildCalendarDay(currentDate, firstDayOfMonth, lastDayOfMonth, today, habits, goalProgress);
                    calendarWeek.Days.Add(calendarDay);
                    currentDate = currentDate.AddDays(1);
                }

                weeks.Add(calendarWeek);
            }

            var habitCalendarData = habits.Select(h => new HabitCalendarData
            {
                Id = h.Id,
                Title = h.Title,
                Color = h.Color ?? "#3b82f6",
                IconName = h.IconName,
                IsActive = h.IsActive,
                CompletionData = h.Completions
                    .GroupBy(c => c.CompletedDate.Date)
                    .ToDictionary(g => g.Key, _ => true),
                ScheduleData = BuildScheduleData(h, firstDayOfCalendar, lastDayOfCalendar)
            }).ToList();

            var stats = await GetCalendarStatsAsync(userId, year, month);

            return new CalendarViewModel
            {
                Year = year,
                Month = month,
                MonthName = CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month),
                Weeks = weeks,
                Habits = habitCalendarData,
                Stats = stats,
                FirstDayOfMonth = firstDayOfMonth,
                LastDayOfMonth = lastDayOfMonth
            };
        }

        public async Task<CalendarStatsViewModel> GetCalendarStatsAsync(string userId, int year, int month)
        {
            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            if (year is < 1970 or > 2100) year = today.Year;
            if (month is < 1 or > 12) month = today.Month;

            var firstDayOfMonth = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
            var lastDayOfMonth = firstDayOfMonth.AddMonths(1).AddDays(-1);
            var lastDayOfMonthExclusive = lastDayOfMonth.AddDays(1);

            // Load completions back at least 90 days before today so cross-month streaks stay accurate
            var streakLookbackStart = today.AddDays(-90);
            var completionStart = firstDayOfMonth < streakLookbackStart ? firstDayOfMonth : streakLookbackStart;
            var completionEndExclusive = lastDayOfMonthExclusive > today.AddDays(1) ? lastDayOfMonthExclusive : today.AddDays(1);

            var habits = await _context.Habits
                .Where(h => h.UserId == userId && h.IsActive)
                .Include(h => h.Completions.Where(c => c.CompletedDate >= completionStart && c.CompletedDate < completionEndExclusive))
                .ToListAsync();

            var goalProgress = await _context.GoalProgresses
                .Include(gp => gp.Goal)
                .Where(gp => gp.Goal.UserId == userId &&
                             gp.CreatedAt >= firstDayOfMonth &&
                             gp.CreatedAt < lastDayOfMonthExclusive)
                .ToListAsync();

            var dailyRates = new List<DailyCompletionRate>();
            var currentDate = firstDayOfMonth;

            while (currentDate <= lastDayOfMonth)
            {
                var scheduledHabits = habits.Where(h => h.IsScheduledForDate(currentDate)).ToList();
                var completedHabits = scheduledHabits.Count(h => h.Completions.Any(c => c.CompletedDate.Date == currentDate.Date));
                var rate = scheduledHabits.Count > 0 ? (decimal)completedHabits / scheduledHabits.Count * 100 : 0;

                dailyRates.Add(new DailyCompletionRate
                {
                    Date = currentDate,
                    Rate = rate
                });

                currentDate = currentDate.AddDays(1);
            }

            var currentStreak = StreakCalculator.CalculateOverallCurrentStreak(habits, today);
            var longestStreak = StreakCalculator.CalculateOverallLongestStreak(habits, firstDayOfMonth, lastDayOfMonth);

            return new CalendarStatsViewModel
            {
                TotalActiveHabits = habits.Count,
                AverageCompletionRate = dailyRates.Count > 0 ? (int)Math.Round(dailyRates.Average(d => d.Rate)) : 0,
                BestDay = dailyRates.Count > 0 ? (int)dailyRates.Max(d => d.Rate) : 0,
                CurrentStreak = currentStreak,
                LongestStreak = longestStreak,
                DailyRates = dailyRates,
                TotalGoalProgress = goalProgress.Count,
                GoalProgressValue = goalProgress.Sum(gp => gp.Value)
            };
        }

        public async Task<List<CalendarHeatmapData>> GetHeatmapDataAsync(string userId, DateTime startDate, DateTime endDate)
        {
            var start = StreakCalculator.NormalizeUtcDate(startDate);
            var end = StreakCalculator.NormalizeUtcDate(endDate);

            if (end < start)
            {
                (start, end) = (end, start);
            }

            if ((end - start).TotalDays > MaxHeatmapDays)
            {
                start = end.AddDays(-MaxHeatmapDays);
            }

            var endExclusive = end.AddDays(1);

            var habits = await _context.Habits
                .Where(h => h.UserId == userId && h.IsActive)
                .Include(h => h.Completions.Where(c => c.CompletedDate >= start && c.CompletedDate < endExclusive))
                .ToListAsync();

            var heatmapData = new List<CalendarHeatmapData>();
            var currentDate = start;

            while (currentDate <= end)
            {
                var scheduledHabits = habits.Where(h => h.IsScheduledForDate(currentDate)).ToList();
                var completedHabits = scheduledHabits.Count(h => h.Completions.Any(c => c.CompletedDate.Date == currentDate.Date));
                var totalHabits = scheduledHabits.Count;

                var completionRate = totalHabits > 0 ? (decimal)completedHabits / totalHabits * 100 : 0;
                var level = CalculateHeatmapLevel(completionRate);

                heatmapData.Add(new CalendarHeatmapData
                {
                    Date = currentDate,
                    CompletedHabits = completedHabits,
                    TotalHabits = totalHabits,
                    CompletionRate = completionRate,
                    Level = level
                });

                currentDate = currentDate.AddDays(1);
            }

            return heatmapData;
        }

        private static CalendarDay BuildCalendarDay(
            DateTime date,
            DateTime firstDayOfMonth,
            DateTime lastDayOfMonth,
            DateTime today,
            List<Habit> habits,
            List<GoalProgress> goalProgress)
        {
            var isCurrentMonth = date >= firstDayOfMonth && date <= lastDayOfMonth;
            var scheduledHabits = habits.Where(h => h.IsActive && h.IsScheduledForDate(date)).ToList();
            var completedHabits = scheduledHabits.Where(h => h.Completions.Any(c => c.CompletedDate.Date == date.Date)).ToList();

            var habitStatuses = scheduledHabits.Select(h => new HabitCompletionStatus
            {
                HabitId = h.Id,
                HabitTitle = h.Title,
                Color = h.Color ?? "#3b82f6",
                IsCompleted = h.Completions.Any(c => c.CompletedDate.Date == date.Date),
                IsScheduled = true
            }).ToList();

            var dayGoalProgress = goalProgress
                .Where(gp => gp.CreatedAt.Date == date.Date)
                .Select(gp => new GoalProgressEntry
                {
                    GoalId = gp.GoalId,
                    GoalTitle = gp.Goal.Title,
                    ProgressValue = gp.Value,
                    Unit = gp.Goal.Unit,
                    Notes = gp.Notes
                }).ToList();

            var completionPercentage = scheduledHabits.Count > 0
                ? (decimal)completedHabits.Count / scheduledHabits.Count * 100
                : 0;

            return new CalendarDay
            {
                Date = date,
                IsCurrentMonth = isCurrentMonth,
                IsToday = date.Date == today.Date,
                HasHabits = scheduledHabits.Any(),
                CompletedHabits = completedHabits.Count,
                TotalScheduledHabits = scheduledHabits.Count,
                CompletionPercentage = completionPercentage,
                HabitStatuses = habitStatuses,
                GoalProgress = dayGoalProgress
            };
        }

        private static Dictionary<DateTime, bool> BuildScheduleData(Habit habit, DateTime startDate, DateTime endDate)
        {
            var scheduleData = new Dictionary<DateTime, bool>();
            var currentDate = startDate.Date;

            while (currentDate <= endDate.Date)
            {
                scheduleData[currentDate] = habit.IsScheduledForDate(currentDate);
                currentDate = currentDate.AddDays(1);
            }

            return scheduleData;
        }

        private static int CalculateHeatmapLevel(decimal completionRate)
        {
            return completionRate switch
            {
                0 => 0,
                > 0 and <= 25 => 1,
                > 25 and <= 50 => 2,
                > 50 and <= 75 => 3,
                > 75 => 4,
                _ => 0
            };
        }
    }
}
