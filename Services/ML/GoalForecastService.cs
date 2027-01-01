using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Implementation;
using Microsoft.ML;
using Microsoft.ML.Transforms.TimeSeries;

namespace HabitGoalTrackerApp.Services.ML;

public class GoalForecastService : IGoalForecastService
{
    private const int MinSsaSeriesDays = 14;
    private const int MinNonZeroProgressDays = 3;
    private const int ForecastHorizonDays = 60;
    private const int MaxProjectionDays = 365;

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GoalForecastService> _logger;

    public GoalForecastService(TimeProvider timeProvider, ILogger<GoalForecastService> logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public GoalForecastResult ForecastGoal(Goal goal)
    {
        if (goal.IsCompleted)
        {
            return new GoalForecastResult(
                goal.Id,
                "Completed",
                goal.CompletedAt?.Date,
                goal.CompletedAt?.Date,
                goal.CompletedAt?.Date,
                0,
                "Completed",
                "Goal reached its target value!");
        }

        var today = StreakCalculator.GetUserLocalToday(_timeProvider);
        var remaining = Math.Max(0, goal.TargetValue - goal.CurrentValue);

        var startDate = goal.CreatedAt.Date > today.AddDays(-90)
            ? goal.CreatedAt.Date
            : today.AddDays(-90);

        var dailyTotals = goal.ProgressEntries
            .GroupBy(p => p.CreatedAt.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => (float)x.Value));

        var series = new List<GoalDailyProgressPoint>();
        var nonZeroDays = 0;
        for (var day = startDate; day <= today; day = day.AddDays(1))
        {
            var val = dailyTotals.TryGetValue(day, out var total) ? total : 0f;
            if (val > 0) nonZeroDays++;
            series.Add(new GoalDailyProgressPoint { Value = val });
        }

        var daysSinceCreation = Math.Max(1, (today - goal.CreatedAt.Date).Days);
        var historicalAvg = (float)(goal.CurrentValue / daysSinceCreation);

        if (series.Count >= MinSsaSeriesDays && nonZeroDays >= MinNonZeroProgressDays)
        {
            try
            {
                return ForecastWithSsa(goal, series, today, remaining, historicalAvg);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SSA forecast failed for goal {GoalId}; falling back to velocity trend.", goal.Id);
            }
        }

        return ForecastWithVelocityTrend(goal, today, remaining, historicalAvg);
    }

    private static GoalForecastResult ForecastWithSsa(
        Goal goal,
        List<GoalDailyProgressPoint> series,
        DateTime today,
        decimal remaining,
        float historicalAvg)
    {
        var mlContext = new MLContext(seed: 42);
        var dataView = mlContext.Data.LoadFromEnumerable(series);

        var windowSize = Math.Clamp(series.Count / 4, 3, 7);
        var pipeline = mlContext.Forecasting.ForecastBySsa(
            outputColumnName: nameof(GoalSsaPrediction.ForecastedValues),
            inputColumnName: nameof(GoalDailyProgressPoint.Value),
            windowSize: windowSize,
            seriesLength: series.Count,
            trainSize: series.Count,
            horizon: ForecastHorizonDays,
            confidenceLevel: 0.80f,
            confidenceLowerBoundColumn: nameof(GoalSsaPrediction.LowerBoundValues),
            confidenceUpperBoundColumn: nameof(GoalSsaPrediction.UpperBoundValues));

        var model = pipeline.Fit(dataView);
        using var engine = model.CreateTimeSeriesEngine<GoalDailyProgressPoint, GoalSsaPrediction>(mlContext);
        var prediction = engine.Predict();

        var forecasted = prediction.ForecastedValues.Select(v => SanitizePositive(v)).ToArray();
        var lower = prediction.LowerBoundValues.Select((v, i) => Math.Min(forecasted[i], SanitizePositive(v))).ToArray();
        var upper = prediction.UpperBoundValues.Select((v, i) => Math.Max(forecasted[i], SanitizePositive(v))).ToArray();

        var meanForecast = forecasted.Average();
        if (meanForecast <= 0.001f && historicalAvg > 0)
        {
            var blend = Math.Max(0.001f, historicalAvg * 0.8f);
            for (var i = 0; i < forecasted.Length; i++)
            {
                forecasted[i] = blend;
                lower[i] = blend * 0.7f;
                upper[i] = blend * 1.3f;
            }
            meanForecast = blend;
        }

        if (meanForecast <= 0.0001f)
        {
            return new GoalForecastResult(
                goal.Id,
                "ML.NET SSA Time-Series",
                null,
                null,
                null,
                0,
                "Insufficient Data",
                "Log more progress entries to project a completion window.");
        }

        var rem = (double)remaining;
        var daysExpected = DaysToReachTarget(rem, forecasted, meanForecast);
        var daysOptimistic = DaysToReachTarget(rem, upper, Math.Max(meanForecast * 1.25f, upper.Average()));
        var daysPessimistic = DaysToReachTarget(rem, lower, Math.Max(0.001f, lower.Average() > 0.001f ? lower.Average() : meanForecast * 0.7f));

        // Guarantee monotonic ordering: optimistic <= expected <= pessimistic
        if (daysOptimistic > daysExpected) daysOptimistic = daysExpected;
        if (daysPessimistic < daysExpected) daysPessimistic = daysExpected;

        var projectedDate = today.AddDays(daysExpected);
        var optimisticDate = today.AddDays(daysOptimistic);
        var pessimisticDate = today.AddDays(daysPessimistic);

        var paceStatus = EvaluatePaceStatus(goal.TargetDate, projectedDate, optimisticDate);
        var summary = BuildSummary(goal, paceStatus, projectedDate, optimisticDate, pessimisticDate);

        return new GoalForecastResult(
            goal.Id,
            "ML.NET SSA Time-Series",
            projectedDate,
            optimisticDate,
            pessimisticDate,
            Math.Round((decimal)meanForecast, 2),
            paceStatus,
            summary);
    }

    private static GoalForecastResult ForecastWithVelocityTrend(
        Goal goal,
        DateTime today,
        decimal remaining,
        float historicalAvg)
    {
        if (historicalAvg <= 0.0001f)
        {
            return new GoalForecastResult(
                goal.Id,
                "Velocity Trend",
                null,
                null,
                null,
                0,
                "Insufficient Data",
                "Add progress entries over multiple days to unlock ML.NET SSA forecasting.");
        }

        var expectedDays = ClampDays((int)Math.Ceiling((double)remaining / historicalAvg));
        var optimisticDays = Math.Min(expectedDays, ClampDays((int)Math.Ceiling((double)remaining / (historicalAvg * 1.25f))));
        var pessimisticDays = Math.Max(expectedDays, ClampDays((int)Math.Ceiling((double)remaining / (historicalAvg * 0.75f))));

        var projectedDate = today.AddDays(expectedDays);
        var optimisticDate = today.AddDays(optimisticDays);
        var pessimisticDate = today.AddDays(pessimisticDays);

        var paceStatus = EvaluatePaceStatus(goal.TargetDate, projectedDate, optimisticDate);
        var summary = BuildSummary(goal, paceStatus, projectedDate, optimisticDate, pessimisticDate);

        return new GoalForecastResult(
            goal.Id,
            "Velocity Trend",
            projectedDate,
            optimisticDate,
            pessimisticDate,
            Math.Round((decimal)historicalAvg, 2),
            paceStatus,
            summary);
    }

    private static int DaysToReachTarget(double remaining, float[] dailyForecast, float fallbackDailyRate)
    {
        double cumulative = 0;
        for (var i = 0; i < dailyForecast.Length; i++)
        {
            cumulative += dailyForecast[i];
            if (cumulative >= remaining)
            {
                return i + 1;
            }
        }

        var stillNeeded = remaining - cumulative;
        var extraDays = fallbackDailyRate > 0.0001f
            ? (int)Math.Ceiling(stillNeeded / fallbackDailyRate)
            : MaxProjectionDays;

        return ClampDays(dailyForecast.Length + extraDays);
    }

    private static int ClampDays(int days) => Math.Clamp(days, 1, MaxProjectionDays);

    private static float SanitizePositive(float value) =>
        float.IsNaN(value) || float.IsInfinity(value) || value < 0 ? 0f : value;

    private static string EvaluatePaceStatus(DateTime? targetDate, DateTime projectedDate, DateTime optimisticDate)
    {
        if (!targetDate.HasValue) return "On Track";

        var target = targetDate.Value.Date;
        if (projectedDate.Date <= target) return "On Track";
        if (optimisticDate.Date <= target) return "At Risk";
        return "Behind Schedule";
    }

    private static string BuildSummary(
        Goal goal,
        string paceStatus,
        DateTime projectedDate,
        DateTime optimisticDate,
        DateTime pessimisticDate)
    {
        if (!goal.TargetDate.HasValue)
        {
            return $"Projected to finish around {projectedDate:MMM dd} ({optimisticDate:MMM dd} – {pessimisticDate:MMM dd}).";
        }

        return paceStatus switch
        {
            "On Track" => $"On track to finish around {projectedDate:MMM dd}, ahead of your {goal.TargetDate.Value:MMM dd} deadline.",
            "At Risk" => $"Projected {projectedDate:MMM dd} (slightly past {goal.TargetDate.Value:MMM dd}), but still reachable in the optimistic window ({optimisticDate:MMM dd}).",
            _ => $"Current pace projects completion around {projectedDate:MMM dd}, trailing your {goal.TargetDate.Value:MMM dd} target."
        };
    }
}
