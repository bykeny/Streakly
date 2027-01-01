using System.Diagnostics.Metrics;
using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Implementation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace HabitGoalTrackerApp.Services.ML;

public class HabitRiskPredictionService : IHabitRiskPredictionService
{
    private static readonly Meter DomainMeter = new("Streakly.Metrics");
    private static readonly Counter<long> PredictionsCounter = DomainMeter.CreateCounter<long>(
        "streakly.ml.predictions", description: "Number of ML.NET habit skip-risk predictions generated.");

    private const int MinPersonalizedSamples = 20;
    private const int FastTreeSampleThreshold = 40;
    private const int MinClassCount = 3;
    private const int HistoryLookbackDays = 90;

    private static readonly string[] FeatureColumns =
    [
        nameof(HabitDayFeatures.DayOfWeek),
        nameof(HabitDayFeatures.IsWeekend),
        nameof(HabitDayFeatures.Rolling7DayRate),
        nameof(HabitDayFeatures.Rolling14DayRate),
        nameof(HabitDayFeatures.CurrentStreak),
        nameof(HabitDayFeatures.DaysSinceLastMiss),
        nameof(HabitDayFeatures.RecentAvgMood),
        nameof(HabitDayFeatures.HabitAgeDays)
    ];

    private static readonly Dictionary<string, string> FeatureDisplayNames = new(StringComparer.Ordinal)
    {
        [nameof(HabitDayFeatures.DayOfWeek)] = "Day of Week",
        [nameof(HabitDayFeatures.IsWeekend)] = "Weekend Pattern",
        [nameof(HabitDayFeatures.Rolling7DayRate)] = "7-Day Consistency",
        [nameof(HabitDayFeatures.Rolling14DayRate)] = "14-Day Consistency",
        [nameof(HabitDayFeatures.CurrentStreak)] = "Current Streak",
        [nameof(HabitDayFeatures.DaysSinceLastMiss)] = "Days Since Last Miss",
        [nameof(HabitDayFeatures.RecentAvgMood)] = "Recent Mood",
        [nameof(HabitDayFeatures.HabitAgeDays)] = "Habit Maturity"
    };

    private static readonly Lock BaselineLock = new();
    private static (ITransformer Model, MlModelTelemetry Telemetry)? _baselineBundle;

    private readonly ApplicationDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<HabitRiskPredictionService> _logger;

    public HabitRiskPredictionService(
        ApplicationDbContext context,
        IMemoryCache cache,
        TimeProvider timeProvider,
        ILogger<HabitRiskPredictionService> logger)
    {
        _context = context;
        _cache = cache;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<HabitRiskReport> GetTodayRiskReportAsync(string userId, CancellationToken cancellationToken = default)
    {
        var today = StreakCalculator.GetUserLocalToday(_timeProvider);
        var cacheKey = MlCacheKeys.HabitRisk(userId, today);

        if (_cache.TryGetValue(cacheKey, out HabitRiskReport? cached) && cached != null)
        {
            return cached;
        }

        var lookbackStart = today.AddDays(-HistoryLookbackDays);

        var activeHabits = await _context.Habits
            .AsNoTracking()
            .Where(h => h.UserId == userId && h.IsActive)
            .Include(h => h.Completions)
            .ToListAsync(cancellationToken);

        var journalEntries = await _context.JournalEntries
            .AsNoTracking()
            .Where(j => j.UserId == userId && j.CreatedAt >= lookbackStart)
            .OrderBy(j => j.CreatedAt)
            .ToListAsync(cancellationToken);

        var mlContext = new MLContext(seed: 42);
        var samples = ExtractHistoricalSamples(activeHabits, journalEntries, lookbackStart, today);

        var skipCount = samples.Count(s => s.Skipped);
        var completeCount = samples.Count - skipCount;

        ITransformer model;
        MlModelTelemetry telemetry;

        if (samples.Count >= MinPersonalizedSamples &&
            skipCount >= MinClassCount &&
            completeCount >= MinClassCount)
        {
            (model, telemetry) = TrainPersonalizedModel(mlContext, samples);
        }
        else
        {
            (model, telemetry) = GetOrTrainBaselineModel(mlContext);
        }

        var predictions = new List<HabitRiskResult>();
        var predictionEngine = mlContext.Model.CreatePredictionEngine<HabitDayFeatures, HabitRiskPrediction>(model);

        foreach (var habit in activeHabits.Where(h => h.IsScheduledForDate(today)))
        {
            var completedDates = habit.Completions.Select(c => c.CompletedDate.Date).ToHashSet();
            var features = BuildFeaturesForDay(habit, completedDates, journalEntries, today);
            var raw = predictionEngine.Predict(features);

            var riskPct = (int)Math.Round(Math.Clamp(raw.Probability, 0.01f, 0.99f) * 100);
            var level = riskPct >= 65 ? "High" : riskPct >= 35 ? "Medium" : "Low";
            var reason = ExplainRisk(features, riskPct);

            predictions.Add(new HabitRiskResult(
                habit.Id,
                habit.Title,
                riskPct,
                level,
                reason,
                telemetry.UsedFallbackBaseline));
        }

        var report = new HabitRiskReport(predictions, telemetry);
        PredictionsCounter.Add(predictions.Count);
        _cache.Set(cacheKey, report, TimeSpan.FromMinutes(5));

        return report;
    }

    private (ITransformer Model, MlModelTelemetry Telemetry) TrainPersonalizedModel(
        MLContext mlContext,
        List<HabitDayFeatures> samples)
    {
        var fullData = mlContext.Data.LoadFromEnumerable(samples);
        var useFastTree = samples.Count >= FastTreeSampleThreshold;
        var algorithmName = useFastTree ? "ML.NET FastTree (Gradient Boosted Trees)" : "ML.NET SDCA Logistic Regression";

        var split = mlContext.Data.TrainTestSplit(fullData, testFraction: 0.2, seed: 42);
        var evalTrainData = split.TrainSet;
        var evalTestData = split.TestSet;

        var testLabels = mlContext.Data.CreateEnumerable<HabitDayFeatures>(evalTestData, reuseRowObject: false)
            .Select(x => x.Skipped)
            .ToList();
        var trainLabels = mlContext.Data.CreateEnumerable<HabitDayFeatures>(evalTrainData, reuseRowObject: false)
            .Select(x => x.Skipped)
            .ToList();

        var canUseHoldout =
            testLabels.Count >= 6 &&
            testLabels.Contains(true) && testLabels.Contains(false) &&
            trainLabels.Contains(true) && trainLabels.Contains(false);

        BinaryClassificationMetrics metrics;
        List<FeatureImportanceItem> topFeatures;

        if (canUseHoldout)
        {
            var evalModel = FitModel(mlContext, evalTrainData, useFastTree);
            var scored = evalModel.Transform(evalTestData);
            metrics = mlContext.BinaryClassification.Evaluate(scored, labelColumnName: "Label");
        }
        else
        {
            var evalModel = FitModel(mlContext, fullData, useFastTree);
            var scored = evalModel.Transform(fullData);
            metrics = mlContext.BinaryClassification.Evaluate(scored, labelColumnName: "Label");
        }

        var finalModel = FitModel(mlContext, fullData, useFastTree);
        topFeatures = ComputeFeatureImportance(mlContext, finalModel, fullData, useFastTree, samples);

        var positiveRate = (double)samples.Count(s => s.Skipped) / samples.Count;
        var telemetry = new MlModelTelemetry(
            AlgorithmName: algorithmName,
            TrainingSampleCount: samples.Count,
            PositiveSkipRate: Math.Round(positiveRate, 3),
            Auc: SanitizeMetric(metrics.AreaUnderRocCurve),
            F1Score: SanitizeMetric(metrics.F1Score),
            Accuracy: SanitizeMetric(metrics.Accuracy),
            UsedFallbackBaseline: false,
            TrainedAtUtc: _timeProvider.GetUtcNow().UtcDateTime,
            TopFeatures: topFeatures);

        _logger.LogInformation(
            "Trained personalized {Algorithm} model on {Samples} samples (AUC={Auc:F3}, F1={F1:F3})",
            algorithmName, samples.Count, telemetry.Auc, telemetry.F1Score);

        return (finalModel, telemetry);
    }

    private (ITransformer Model, MlModelTelemetry Telemetry) GetOrTrainBaselineModel(MLContext mlContext)
    {
        if (_baselineBundle.HasValue)
        {
            return _baselineBundle.Value;
        }

        lock (BaselineLock)
        {
            if (_baselineBundle.HasValue)
            {
                return _baselineBundle.Value;
            }

            var synthetic = GenerateSyntheticBaselineSamples();
            var data = mlContext.Data.LoadFromEnumerable(synthetic);
            var split = mlContext.Data.TrainTestSplit(data, testFraction: 0.2, seed: 42);
            var evalModel = FitModel(mlContext, split.TrainSet, useFastTree: true);
            var metrics = mlContext.BinaryClassification.Evaluate(evalModel.Transform(split.TestSet), labelColumnName: "Label");

            var finalModel = FitModel(mlContext, data, useFastTree: true);
            var topFeatures = ComputeFeatureImportance(mlContext, finalModel, data, useFastTree: true, synthetic);

            var telemetry = new MlModelTelemetry(
                AlgorithmName: "Baseline FastTree (Personalizes at 20+ days)",
                TrainingSampleCount: synthetic.Count,
                PositiveSkipRate: Math.Round((double)synthetic.Count(s => s.Skipped) / synthetic.Count, 3),
                Auc: SanitizeMetric(metrics.AreaUnderRocCurve),
                F1Score: SanitizeMetric(metrics.F1Score),
                Accuracy: SanitizeMetric(metrics.Accuracy),
                UsedFallbackBaseline: true,
                TrainedAtUtc: _timeProvider.GetUtcNow().UtcDateTime,
                TopFeatures: topFeatures);

            _baselineBundle = (finalModel, telemetry);
            return _baselineBundle.Value;
        }
    }

    private static ITransformer FitModel(MLContext mlContext, IDataView trainingData, bool useFastTree)
    {
        var preprocess = mlContext.Transforms
            .Concatenate("Features", FeatureColumns)
            .Append(mlContext.Transforms.NormalizeMinMax("Features"));

        if (useFastTree)
        {
            return preprocess
                .Append(mlContext.BinaryClassification.Trainers.FastTree(
                    labelColumnName: "Label",
                    featureColumnName: "Features",
                    numberOfLeaves: 10,
                    numberOfTrees: 40,
                    minimumExampleCountPerLeaf: 2))
                .Fit(trainingData);
        }

        return preprocess
            .Append(mlContext.BinaryClassification.Trainers.SdcaLogisticRegression(
                labelColumnName: "Label",
                featureColumnName: "Features"))
            .Fit(trainingData);
    }

    private List<FeatureImportanceItem> ComputeFeatureImportance(
        MLContext mlContext,
        ITransformer model,
        IDataView data,
        bool useFastTree,
        List<HabitDayFeatures> samples)
    {
        try
        {
            // Transform data through the preprocessing steps (all steps except final trainer)
            if (model is TransformerChain<ITransformer> chain && chain.Count() >= 2)
            {
                var transformed = chain.Take(chain.Count() - 1)
                    .Aggregate(data, (current, step) => step.Transform(current));

                var lastTransformer = chain.LastTransformer;

                if (useFastTree && lastTransformer is ISingleFeaturePredictionTransformer<object> ftTransformer)
                {
                    var pfi = mlContext.BinaryClassification.PermutationFeatureImportance(
                        ftTransformer,
                        transformed,
                        labelColumnName: "Label",
                        permutationCount: 3);

                    if (pfi.Length == FeatureColumns.Length)
                    {
                        var items = pfi
                            .Select((stats, idx) => new
                            {
                                Name = FeatureColumns[idx],
                                Score = Math.Abs(SanitizeMetric(stats.AreaUnderRocCurve.Mean))
                            })
                            .OrderByDescending(x => x.Score)
                            .Take(4)
                            .ToList();

                        var total = items.Sum(x => x.Score);
                        if (total > 0.0001)
                        {
                            return items
                                .Select(x => new FeatureImportanceItem(
                                    x.Name,
                                    FeatureDisplayNames[x.Name],
                                    Math.Round(x.Score / total, 3)))
                                .ToList();
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "PFI calculation fell back to correlation weights.");
        }

        // Fallback: compute absolute point-biserial correlation with Skipped label
        return ComputeCorrelationWeights(samples);
    }

    private static List<FeatureImportanceItem> ComputeCorrelationWeights(List<HabitDayFeatures> samples)
    {
        if (samples.Count == 0)
        {
            return [];
        }

        var labels = samples.Select(s => s.Skipped ? 1.0 : 0.0).ToArray();
        var selectors = new (string Name, Func<HabitDayFeatures, double> Getter)[]
        {
            (nameof(HabitDayFeatures.DayOfWeek), s => s.DayOfWeek),
            (nameof(HabitDayFeatures.IsWeekend), s => s.IsWeekend),
            (nameof(HabitDayFeatures.Rolling7DayRate), s => s.Rolling7DayRate),
            (nameof(HabitDayFeatures.Rolling14DayRate), s => s.Rolling14DayRate),
            (nameof(HabitDayFeatures.CurrentStreak), s => s.CurrentStreak),
            (nameof(HabitDayFeatures.DaysSinceLastMiss), s => s.DaysSinceLastMiss),
            (nameof(HabitDayFeatures.RecentAvgMood), s => s.RecentAvgMood),
            (nameof(HabitDayFeatures.HabitAgeDays), s => s.HabitAgeDays)
        };

        var scored = selectors
            .Select(sel => (sel.Name, Corr: Math.Abs(PearsonCorrelation(samples.Select(sel.Getter).ToArray(), labels))))
            .OrderByDescending(x => x.Corr)
            .Take(4)
            .ToList();

        var total = scored.Sum(x => x.Corr);
        if (total <= 0.0001)
        {
            return scored
                .Select(x => new FeatureImportanceItem(x.Name, FeatureDisplayNames[x.Name], 0.25))
                .ToList();
        }

        return scored
            .Select(x => new FeatureImportanceItem(
                x.Name,
                FeatureDisplayNames[x.Name],
                Math.Round(x.Corr / total, 3)))
            .ToList();
    }

    private static double PearsonCorrelation(double[] xs, double[] ys)
    {
        var n = xs.Length;
        if (n < 2) return 0;

        var meanX = xs.Average();
        var meanY = ys.Average();
        double num = 0, denX = 0, denY = 0;

        for (var i = 0; i < n; i++)
        {
            var dx = xs[i] - meanX;
            var dy = ys[i] - meanY;
            num += dx * dy;
            denX += dx * dx;
            denY += dy * dy;
        }

        var denom = Math.Sqrt(denX * denY);
        return denom > 1e-9 ? num / denom : 0;
    }

    private static List<HabitDayFeatures> ExtractHistoricalSamples(
        List<Habit> habits,
        List<JournalEntry> journalEntries,
        DateTime lookbackStart,
        DateTime today)
    {
        var samples = new List<HabitDayFeatures>();
        var yesterday = today.AddDays(-1);

        foreach (var habit in habits)
        {
            var completedDates = habit.Completions
                .Select(c => c.CompletedDate.Date)
                .ToHashSet();

            var start = habit.CreatedAt.Date > lookbackStart.Date
                ? habit.CreatedAt.Date
                : lookbackStart.Date;

            for (var day = start; day <= yesterday; day = day.AddDays(1))
            {
                if (!habit.IsScheduledForDate(day))
                {
                    continue;
                }

                var features = BuildFeaturesForDay(habit, completedDates, journalEntries, day);
                features.Skipped = !completedDates.Contains(day);
                samples.Add(features);
            }
        }

        return samples;
    }

    private static HabitDayFeatures BuildFeaturesForDay(
        Habit habit,
        HashSet<DateTime> completedDates,
        List<JournalEntry> journalEntries,
        DateTime targetDay)
    {
        var day = targetDay.Date;
        var isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 1f : 0f;

        var rate7 = ComputeRollingRate(habit, completedDates, day, 7);
        var rate14 = ComputeRollingRate(habit, completedDates, day, 14);
        var streakEntering = ComputeStreakBeforeDay(habit, completedDates, day);
        var daysSinceLastMiss = ComputeDaysSinceLastMiss(habit, completedDates, day);

        var moodStart = day.AddDays(-3);
        var recentMoods = journalEntries
            .Where(j => j.CreatedAt.Date >= moodStart && j.CreatedAt.Date < day)
            .Select(j => (float)j.Mood)
            .ToList();
        var recentAvgMood = recentMoods.Count > 0 ? recentMoods.Average() : 3.0f;

        var ageDays = Math.Max(0, (day - habit.CreatedAt.Date).Days);

        return new HabitDayFeatures
        {
            DayOfWeek = (float)day.DayOfWeek,
            IsWeekend = isWeekend,
            Rolling7DayRate = rate7,
            Rolling14DayRate = rate14,
            CurrentStreak = streakEntering,
            DaysSinceLastMiss = daysSinceLastMiss,
            RecentAvgMood = recentAvgMood,
            HabitAgeDays = ageDays
        };
    }

    private static float ComputeRollingRate(Habit habit, HashSet<DateTime> completedDates, DateTime targetDay, int windowDays)
    {
        var scheduled = 0;
        var completed = 0;

        for (var i = 1; i <= windowDays; i++)
        {
            var d = targetDay.AddDays(-i);
            if (d < habit.CreatedAt.Date) break;
            if (!habit.IsScheduledForDate(d)) continue;

            scheduled++;
            if (completedDates.Contains(d))
            {
                completed++;
            }
        }

        return scheduled > 0 ? (float)completed / scheduled : 0.5f;
    }

    private static float ComputeStreakBeforeDay(Habit habit, HashSet<DateTime> completedDates, DateTime targetDay)
    {
        var streak = 0;
        var unscheduledInRow = 0;

        for (var i = 1; i <= 60; i++)
        {
            var d = targetDay.AddDays(-i);
            if (d < habit.CreatedAt.Date) break;

            if (!habit.IsScheduledForDate(d))
            {
                unscheduledInRow++;
                if (unscheduledInRow >= 7) break;
                continue;
            }

            unscheduledInRow = 0;
            if (completedDates.Contains(d))
            {
                streak++;
            }
            else
            {
                break;
            }
        }

        return streak;
    }

    private static float ComputeDaysSinceLastMiss(Habit habit, HashSet<DateTime> completedDates, DateTime targetDay)
    {
        for (var i = 1; i <= 30; i++)
        {
            var d = targetDay.AddDays(-i);
            if (d < habit.CreatedAt.Date) return i;
            if (!habit.IsScheduledForDate(d)) continue;
            if (!completedDates.Contains(d))
            {
                return i;
            }
        }

        return 30f;
    }

    private static string ExplainRisk(HabitDayFeatures f, int riskPct)
    {
        var factors = new List<string>();

        if (riskPct >= 50)
        {
            if (f.Rolling7DayRate < 0.55f)
                factors.Add($"lower 7-day consistency ({Math.Round(f.Rolling7DayRate * 100)}%)");
            if (f.IsWeekend > 0.5f)
                factors.Add("weekend dip pattern");
            if (f.RecentAvgMood < 2.8f)
                factors.Add($"lower recent mood ({f.RecentAvgMood:F1}/5)");
            if (f.CurrentStreak <= 1f)
                factors.Add("no active streak momentum");

            return factors.Count > 0
                ? $"Driven by {string.Join(" + ", factors.Take(2))}"
                : "Recent completion cadence indicates elevated skip risk";
        }

        if (f.CurrentStreak >= 5f)
            return $"Strong {f.CurrentStreak:F0}-day streak momentum";
        if (f.Rolling7DayRate >= 0.8f)
            return $"High 7-day consistency ({Math.Round(f.Rolling7DayRate * 100)}%)";
        if (f.RecentAvgMood >= 3.8f)
            return "Positive recent mood supports follow-through";

        return "Steady routine trajectory";
    }

    private static List<HabitDayFeatures> GenerateSyntheticBaselineSamples()
    {
        var rng = new Random(1337);
        var list = new List<HabitDayFeatures>(240);

        for (var i = 0; i < 240; i++)
        {
            var dow = rng.Next(0, 7);
            var isWeekend = dow is 0 or 6 ? 1f : 0f;
            var rate7 = (float)rng.NextDouble();
            var rate14 = Math.Clamp(rate7 + (float)(rng.NextDouble() * 0.25 - 0.125), 0f, 1f);
            var streak = rate7 > 0.6f ? rng.Next(2, 20) : rng.Next(0, 4);
            var daysSinceMiss = streak > 0 ? Math.Min(30, streak) : rng.Next(1, 3);
            var mood = (float)(1.5 + rng.NextDouble() * 3.5);
            var age = rng.Next(5, 90);

            var skipLogit =
                (1f - rate7) * 2.4f +
                isWeekend * 1.1f +
                (3.0f - mood) * 0.7f -
                Math.Min(streak, 10f) * 0.12f -
                0.7f;

            var skipProb = 1.0 / (1.0 + Math.Exp(-skipLogit));
            var skipped = rng.NextDouble() < skipProb;

            list.Add(new HabitDayFeatures
            {
                DayOfWeek = dow,
                IsWeekend = isWeekend,
                Rolling7DayRate = rate7,
                Rolling14DayRate = rate14,
                CurrentStreak = streak,
                DaysSinceLastMiss = daysSinceMiss,
                RecentAvgMood = mood,
                HabitAgeDays = age,
                Skipped = skipped
            });
        }

        return list;
    }

    private static double SanitizeMetric(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 0;
        }

        return Math.Round(value, 3);
    }
}
