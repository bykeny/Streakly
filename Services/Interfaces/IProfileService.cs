namespace HabitGoalTrackerApp.Services.Interfaces;

public record ProfileStats(int TotalHabits, int TotalGoals, int CompletedGoals, int CurrentStreak);

public interface IProfileService
{
    Task<ProfileStats> GetProfileStatsAsync(string userId);
}
