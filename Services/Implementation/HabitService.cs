using System.Diagnostics.Metrics;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace HabitGoalTrackerApp.Services.Implementation
{
    public class HabitService : IHabitService
    {
        private static readonly Meter DomainMeter = new("Streakly.Metrics");
        private static readonly Counter<long> HabitsCompletedCounter = DomainMeter.CreateCounter<long>(
            "streakly.habits.completed", description: "Number of habit completions logged.");

        private readonly ApplicationDbContext _context;
        private readonly IGoalService _goalService;
        private readonly ILogger<HabitService> _logger;
        private readonly TimeProvider _timeProvider;
        private readonly IMemoryCache _cache;

        public HabitService(
            ApplicationDbContext dbContext,
            IGoalService goalService,
            ILogger<HabitService> logger,
            TimeProvider timeProvider,
            IMemoryCache cache)
        {
            _context = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
            _goalService = goalService ?? throw new ArgumentNullException(nameof(goalService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        public async Task<Habit> CreateHabitAsync(CreateHabitViewModel model, string userId)
        {
            var customDaysJson = model.RepeatType == RepeatType.Custom && model.CustomDays.Any()
                ? System.Text.Json.JsonSerializer.Serialize(model.CustomDays.Distinct().OrderBy(d => d).ToArray())
                : null;

            var habit = new Habit
            {
                Title = model.Title,
                Description = model.Description,
                IconName = model.IconName,
                Color = model.Color ?? "#3b82f6",
                RepeatType = model.RepeatType,
                CustomDays = customDaysJson,
                UserId = userId,
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
                IsActive = true
            };

            _context.Habits.Add(habit);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Created habit {HabitId} ({RepeatType}) for user {UserId}", habit.Id, habit.RepeatType, userId);

            return habit;
        }

        public async Task<bool> DeleteHabitAsync(int id, string userId)
        {
            var habit = await GetHabitByIdAsync(id, userId);
            if (habit == null)
            {
                return false;
            }

            _context.Habits.Remove(habit);
            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<DashboardViewModel> GetDashboardDataAsync(string userId)
        {
            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var habits = (await GetUserHabitsAsync(userId)).ToList();
            var activeHabits = habits.Where(h => h.IsActive).ToList();
            var habitsList = new List<HabitListViewModel>(activeHabits.Count);

            var totalScheduledDays = 0;
            var totalCompletedDays = 0;

            foreach (var habit in activeHabits)
            {
                var completedDates = habit.Completions
                    .Select(c => c.CompletedDate.Date)
                    .ToHashSet();

                var isScheduledToday = habit.IsScheduledForDate(today);
                var isCompletedToday = completedDates.Contains(today);
                var streak = StreakCalculator.CalculateHabitStreak(habit, today);

                var last7Days = new List<bool>(7);
                for (int i = 6; i >= 0; i--)
                {
                    var date = today.AddDays(-i);
                    var wasScheduled = habit.IsScheduledForDate(date);
                    var wasCompleted = completedDates.Contains(date);

                    if (wasScheduled)
                    {
                        totalScheduledDays++;
                        if (wasCompleted)
                        {
                            totalCompletedDays++;
                        }
                    }

                    last7Days.Add(wasCompleted || !wasScheduled);
                }

                habitsList.Add(new HabitListViewModel
                {
                    Id = habit.Id,
                    Title = habit.Title,
                    Description = habit.Description,
                    IconName = habit.IconName,
                    Color = habit.Color,
                    IsActive = habit.IsActive,
                    CreatedAt = habit.CreatedAt,
                    CurrentStreak = streak,
                    IsCompletedToday = isCompletedToday,
                    IsScheduledToday = isScheduledToday,
                    RepeatScheduleDisplay = habit.GetRepeatScheduleDisplay(),
                    Last7Days = last7Days
                });
            }

            var completedTodayCount = habitsList.Count(h => h.IsScheduledToday && h.IsCompletedToday);
            var longestStreak = habitsList.Count > 0 ? habitsList.Max(h => h.CurrentStreak) : 0;
            var overallDailyStreak = StreakCalculator.CalculateOverallCurrentStreak(activeHabits, today);
            var weeklyRate = totalScheduledDays > 0 ? (double)totalCompletedDays / totalScheduledDays * 100 : 0;

            var last7DaysRates = new List<DashboardDailyRate>(7);
            for (int i = 6; i >= 0; i--)
            {
                var date = today.AddDays(-i);
                var scheduledOnDay = activeHabits.Where(h => h.IsScheduledForDate(date)).ToList();
                var completedOnDay = scheduledOnDay.Count(h => h.Completions.Any(c => c.CompletedDate.Date == date));
                var rate = scheduledOnDay.Count > 0 ? Math.Round((double)completedOnDay / scheduledOnDay.Count * 100, 1) : 0;
                last7DaysRates.Add(new DashboardDailyRate(date, rate, completedOnDay, scheduledOnDay.Count));
            }

            var activeGoals = await _goalService.GetActiveGoalsSummaryAsync(userId);

            return new DashboardViewModel
            {
                UserName = userId,
                TotalHabits = habitsList.Count,
                CompletedTodayCount = completedTodayCount,
                CurrentLongestStreak = longestStreak,
                OverallDailyStreak = overallDailyStreak,
                WeeklyCompletionRate = Math.Round(weeklyRate, 1),
                Last7DaysRates = last7DaysRates,
                TodaysHabits = habitsList.Where(h => h.IsScheduledToday).Take(5).ToList(),
                ActiveGoals = activeGoals.ToList()
            };
        }

        public async Task<Habit?> GetHabitByIdAsync(int id, string userId)
        {
            return await _context.Habits
                .Include(h => h.Completions)
                .FirstOrDefaultAsync(h => h.Id == id && h.UserId == userId);
        }

        public async Task<IEnumerable<HabitCompletion>> GetHabitCompletionsAsync(int habitId, DateTime startDate, DateTime endDate)
        {
            var start = StreakCalculator.NormalizeUtcDate(startDate);
            var endExclusive = StreakCalculator.NormalizeUtcDate(endDate).AddDays(1);

            return await _context.HabitCompletions
                .Where(hc => hc.HabitId == habitId &&
                             hc.CompletedDate >= start &&
                             hc.CompletedDate < endExclusive)
                .OrderBy(hc => hc.CompletedDate)
                .ToListAsync();
        }

        public async Task<int> GetHabitStreakAsync(int habitId)
        {
            var habit = await _context.Habits
                .Include(h => h.Completions)
                .FirstOrDefaultAsync(h => h.Id == habitId);

            if (habit == null)
            {
                return 0;
            }

            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            return StreakCalculator.CalculateHabitStreak(habit, today);
        }

        public async Task<IEnumerable<Habit>> GetUserHabitsAsync(string userId)
        {
            return await _context.Habits
                .Where(h => h.UserId == userId)
                .Include(h => h.Completions)
                .OrderByDescending(h => h.CreatedAt)
                .ToListAsync();
        }

        public async Task<bool> MarkHabitCompleteAsync(int habitId, string userId, DateTime? date = null)
        {
            var habit = await GetHabitByIdAsync(habitId, userId);
            if (habit == null)
            {
                return false;
            }

            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var completionDate = date.HasValue ? StreakCalculator.NormalizeUtcDate(date.Value) : today;
            var nextDay = completionDate.AddDays(1);

            var existingCompletion = await _context.HabitCompletions
                .FirstOrDefaultAsync(hc => hc.HabitId == habitId &&
                                           hc.CompletedDate >= completionDate &&
                                           hc.CompletedDate < nextDay);

            if (existingCompletion != null)
            {
                return true;
            }

            var completion = new HabitCompletion
            {
                HabitId = habitId,
                CompletedDate = completionDate,
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
            };

            _context.HabitCompletions.Add(completion);
            await _context.SaveChangesAsync();
            HabitsCompletedCounter.Add(1);
            _cache.Remove(MlCacheKeys.HabitRisk(userId, today));
            return true;
        }

        public async Task<bool> UnmarkHabitCompleteAsync(int habitId, string userId, DateTime? date = null)
        {
            var habit = await GetHabitByIdAsync(habitId, userId);
            if (habit == null)
            {
                return false;
            }

            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var completionDate = date.HasValue ? StreakCalculator.NormalizeUtcDate(date.Value) : today;
            var nextDay = completionDate.AddDays(1);

            var completion = await _context.HabitCompletions
                .FirstOrDefaultAsync(hc => hc.HabitId == habitId &&
                                           hc.CompletedDate >= completionDate &&
                                           hc.CompletedDate < nextDay);

            if (completion == null)
            {
                return true;
            }

            _context.HabitCompletions.Remove(completion);
            await _context.SaveChangesAsync();
            _cache.Remove(MlCacheKeys.HabitRisk(userId, today));
            return true;
        }

        public async Task<bool> UpdateHabitAsync(int id, EditHabitViewModel model, string userId)
        {
            var habit = await GetHabitByIdAsync(id, userId);
            if (habit == null) return false;

            var customDaysJson = model.RepeatType == RepeatType.Custom && model.CustomDays.Any()
                ? System.Text.Json.JsonSerializer.Serialize(model.CustomDays.Distinct().OrderBy(d => d).ToArray())
                : null;

            habit.Title = model.Title;
            habit.Description = model.Description;
            habit.IconName = model.IconName;
            habit.Color = model.Color;
            habit.IsActive = model.IsActive;
            habit.RepeatType = model.RepeatType;
            habit.CustomDays = customDaysJson;

            await _context.SaveChangesAsync();

            _logger.LogInformation("Updated habit {HabitId} ({RepeatType}) for user {UserId}", habit.Id, habit.RepeatType, userId);

            return true;
        }

        public async Task<bool> ToggleHabitStatusAsync(int id, bool isActive, string userId)
        {
            var habit = await GetHabitByIdAsync(id, userId);
            if (habit == null)
            {
                return false;
            }

            habit.IsActive = isActive;
            await _context.SaveChangesAsync();

            _logger.LogInformation("Toggled habit {HabitId} status to {IsActive} for user {UserId}", id, isActive, userId);
            return true;
        }

        public async Task<bool> IsHabitCompletedTodayAsync(int habitId)
        {
            var today = StreakCalculator.GetUserLocalToday(_timeProvider);
            var tomorrow = today.AddDays(1);

            return await _context.HabitCompletions
                .AnyAsync(hc => hc.HabitId == habitId &&
                                hc.CompletedDate >= today &&
                                hc.CompletedDate < tomorrow);
        }
    }
}
