using HabitGoalTrackerApp.Models;

namespace HabitGoalTrackerApp.Services.ML;

public interface IGoalForecastService
{
    GoalForecastResult ForecastGoal(Goal goal);
}
