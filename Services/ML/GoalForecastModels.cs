namespace HabitGoalTrackerApp.Services.ML;

public sealed class GoalDailyProgressPoint
{
    public float Value { get; set; }
}

public sealed class GoalSsaPrediction
{
    public float[] ForecastedValues { get; set; } = [];
    public float[] LowerBoundValues { get; set; } = [];
    public float[] UpperBoundValues { get; set; } = [];
}

public sealed record GoalForecastResult(
    int GoalId,
    string Method,
    DateTime? ProjectedCompletionDate,
    DateTime? OptimisticCompletionDate,
    DateTime? PessimisticCompletionDate,
    decimal PredictedDailyVelocity,
    string PaceStatus,
    string Summary);
