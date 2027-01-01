namespace HabitGoalTrackerApp.Services.ML;

public interface IHabitRiskPredictionService
{
    Task<HabitRiskReport> GetTodayRiskReportAsync(string userId, CancellationToken cancellationToken = default);
}
