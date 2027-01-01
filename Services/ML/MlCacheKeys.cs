namespace HabitGoalTrackerApp.Services.ML;

public static class MlCacheKeys
{
    public static string HabitRisk(string userId, DateTime todayUtc) =>
        $"ml:habit-risk:{userId}:{todayUtc:yyyyMMdd}";
}
