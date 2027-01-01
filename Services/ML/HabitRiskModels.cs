using Microsoft.ML.Data;

namespace HabitGoalTrackerApp.Services.ML;

public sealed class HabitDayFeatures
{
    public float DayOfWeek { get; set; }
    public float IsWeekend { get; set; }
    public float Rolling7DayRate { get; set; }
    public float Rolling14DayRate { get; set; }
    public float CurrentStreak { get; set; }
    public float DaysSinceLastMiss { get; set; }
    public float RecentAvgMood { get; set; }
    public float HabitAgeDays { get; set; }

    [ColumnName("Label")]
    public bool Skipped { get; set; }
}

public sealed class HabitRiskPrediction
{
    [ColumnName("PredictedLabel")]
    public bool LikelyToSkip { get; set; }

    public float Probability { get; set; }
    public float Score { get; set; }
}

public sealed record FeatureImportanceItem(
    string FeatureName,
    string DisplayName,
    double Weight);

public sealed record MlModelTelemetry(
    string AlgorithmName,
    int TrainingSampleCount,
    double PositiveSkipRate,
    double Auc,
    double F1Score,
    double Accuracy,
    bool UsedFallbackBaseline,
    DateTime TrainedAtUtc,
    List<FeatureImportanceItem> TopFeatures);

public sealed record HabitRiskResult(
    int HabitId,
    string HabitTitle,
    int SkipRiskPercentage,
    string RiskLevel,
    string TopReason,
    bool IsFallbackBaseline);

public sealed record HabitRiskReport(
    List<HabitRiskResult> Predictions,
    MlModelTelemetry Telemetry);
