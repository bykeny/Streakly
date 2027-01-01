using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HabitGoalTrackerApp.Services.Implementation;

public class ProfileService : IProfileService
{
    private readonly ApplicationDbContext _context;
    private readonly TimeProvider _timeProvider;

    public ProfileService(ApplicationDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<ProfileStats> GetProfileStatsAsync(string userId)
    {
        var totalHabits = await _context.Habits.CountAsync(h => h.UserId == userId);
        var totalGoals = await _context.Goals.CountAsync(g => g.UserId == userId);
        var completedGoals = await _context.Goals.CountAsync(g => g.UserId == userId && g.CompletedAt != null);

        var activeHabits = await _context.Habits
            .Where(h => h.UserId == userId && h.IsActive)
            .Include(h => h.Completions)
            .ToListAsync();

        var today = StreakCalculator.GetUserLocalToday(_timeProvider);
        var currentStreak = StreakCalculator.CalculateOverallCurrentStreak(activeHabits, today);

        return new ProfileStats(totalHabits, totalGoals, completedGoals, currentStreak);
    }
}
