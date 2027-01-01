using System.ComponentModel;
using System.Text.Json;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using Microsoft.Extensions.AI;

namespace HabitGoalTrackerApp.Services.AI;

public sealed class CoachToolFactory
{
    private readonly IHabitService _habitService;
    private readonly IGoalService _goalService;
    private readonly IHabitRiskPredictionService _riskService;
    private readonly IGoalForecastService _forecastService;
    private readonly IJournalSemanticSearchService _semanticSearch;
    private readonly TimeProvider _timeProvider;

    public CoachToolFactory(
        IHabitService habitService,
        IGoalService goalService,
        IHabitRiskPredictionService riskService,
        IGoalForecastService forecastService,
        IJournalSemanticSearchService semanticSearch,
        TimeProvider timeProvider)
    {
        _habitService = habitService;
        _goalService = goalService;
        _riskService = riskService;
        _forecastService = forecastService;
        _semanticSearch = semanticSearch;
        _timeProvider = timeProvider;
    }

    public IList<AITool> CreateToolsForUser(
        string userId,
        Action<CoachToolCallRecord>? onToolInvoked = null,
        Action<CoachProposedAction>? onActionProposed = null)
    {
        return
        [
            AIFunctionFactory.Create(
                async () =>
                {
                    var today = StreakCalculator.GetUserLocalToday(_timeProvider);
                    var habits = (await _habitService.GetUserHabitsAsync(userId))
                        .Where(h => h.IsActive && h.IsScheduledForDate(today))
                        .Select(h => new
                        {
                            h.Id,
                            h.Title,
                            Schedule = h.GetRepeatScheduleDisplay(),
                            CompletedToday = h.Completions.Any(c => c.CompletedDate.Date == today),
                            CurrentStreak = StreakCalculator.CalculateHabitStreak(h, today)
                        })
                        .ToList();

                    onToolInvoked?.Invoke(new CoachToolCallRecord(
                        "get_today_habits",
                        "Checked today's habits",
                        $"{habits.Count(h => h.CompletedToday)}/{habits.Count} completed"));

                    return JsonSerializer.Serialize(habits);
                },
                name: "get_today_habits",
                description: "Returns the current user's active habits scheduled for today, completion status, and streaks."),

            AIFunctionFactory.Create(
                async () =>
                {
                    var report = await _riskService.GetTodayRiskReportAsync(userId);
                    onToolInvoked?.Invoke(new CoachToolCallRecord(
                        "get_habit_risk_scores",
                        "Analyzed ML.NET skip-risk scores",
                        $"AUC {report.Telemetry.Auc:F2} · {report.Predictions.Count} habits"));

                    var ordered = report.Predictions
                        .OrderByDescending(p => p.SkipRiskPercentage)
                        .ToList();
                    var highest = ordered.FirstOrDefault();

                    return JsonSerializer.Serialize(new
                    {
                        note = "Predictions are sorted from HIGHEST skip risk to LOWEST. Higher skipRiskPercentage means MORE likely to skip. Low risk means strong consistency and low chance of skipping.",
                        highestSkipRiskHabit = highest == null ? null : new
                        {
                            highest.HabitTitle,
                            highest.SkipRiskPercentage,
                            highest.RiskLevel,
                            reason = highest.TopReason
                        },
                        report.Telemetry.AlgorithmName,
                        report.Telemetry.Auc,
                        report.Telemetry.F1Score,
                        report.Telemetry.UsedFallbackBaseline,
                        Predictions = ordered.Select(p => new
                        {
                            p.HabitId,
                            p.HabitTitle,
                            riskLevel = p.RiskLevel,
                            skipRiskPercentage = p.SkipRiskPercentage,
                            isHighRisk = p.SkipRiskPercentage >= 55,
                            riskExplanation = p.TopReason,
                            p.IsFallbackBaseline
                        })
                    });
                },
                name: "get_habit_risk_scores",
                description: "Runs the ML.NET skip-risk classifier to return today's skip probabilities, risk reasons, and model AUC telemetry."),

            AIFunctionFactory.Create(
                async ([Description("Natural language search query for journal entries")] string query,
                       [Description("Maximum entries to return (1-8)")] int topK = 5) =>
                {
                    var safeTopK = Math.Clamp(topK, 1, 8);
                    var matches = await _semanticSearch.SearchAsync(userId, query, safeTopK);
                    onToolInvoked?.Invoke(new CoachToolCallRecord(
                        "search_journal_semantically",
                        "Searched journal semantically",
                        $"\"{query}\" → {matches.Count} match(es)"));

                    return JsonSerializer.Serialize(matches.Select(m => new
                    {
                        m.Id,
                        m.Title,
                        Date = m.CreatedAt.ToString("yyyy-MM-dd"),
                        Mood = m.Mood.ToString(),
                        m.Tags,
                        m.ContentPreview,
                        m.SimilarityScore,
                        m.MatchedSemantically
                    }));
                },
                name: "search_journal_semantically",
                description: "Performs hybrid semantic + keyword vector search over the current user's journal entries."),

            AIFunctionFactory.Create(
                async () =>
                {
                    var goals = (await _goalService.GetUserGoalsAsync(userId))
                        .Where(g => !g.IsCompleted)
                        .Select(g =>
                        {
                            var f = _forecastService.ForecastGoal(g);
                            return new
                            {
                                g.Id,
                                g.Title,
                                g.CurrentValue,
                                g.TargetValue,
                                g.Unit,
                                TargetDate = g.TargetDate?.ToString("yyyy-MM-dd"),
                                f.Method,
                                f.PaceStatus,
                                ProjectedDate = f.ProjectedCompletionDate?.ToString("yyyy-MM-dd"),
                                f.PredictedDailyVelocity,
                                f.Summary
                            };
                        })
                        .ToList();

                    onToolInvoked?.Invoke(new CoachToolCallRecord(
                        "get_goal_forecasts",
                        "Checked ML.NET goal forecasts",
                        $"{goals.Count} active goal(s)"));

                    return JsonSerializer.Serialize(goals);
                },
                name: "get_goal_forecasts",
                description: "Returns active goals along with ML.NET SSA time-series completion forecasts and pace status."),

            AIFunctionFactory.Create(
                async ([Description("The ID of the habit to propose completing today")] int habitId) =>
                {
                    var habit = await _habitService.GetHabitByIdAsync(habitId, userId);
                    if (habit == null)
                    {
                        return "Habit not found for the current user.";
                    }

                    var action = new CoachProposedAction(
                        ActionId: Guid.NewGuid().ToString("N")[..12],
                        ActionType: "complete_habit",
                        Title: $"Mark '{habit.Title}' complete today",
                        Description: $"Confirm to log today's completion for {habit.Title}.",
                        HabitId: habit.Id,
                        HabitTitle: habit.Title);

                    onToolInvoked?.Invoke(new CoachToolCallRecord(
                        "propose_habit_check_in",
                        "Proposed habit check-in",
                        habit.Title));
                    onActionProposed?.Invoke(action);

                    return $"Proposed check-in card shown to user for '{habit.Title}'. Wait for the user to confirm — do NOT say it is already saved.";
                },
                name: "propose_habit_check_in",
                description: "Shows a human-in-the-loop confirmation card to mark one of the user's habits complete today. Does not modify the database directly."),

            AIFunctionFactory.Create(
                ([Description("Short title of the suggested habit")] string title,
                 [Description("Helpful brief description of the habit")] string description,
                 [Description("Daily, Weekdays, or Weekends")] string repeatType = "Daily") =>
                {
                    var parsedRepeat = Enum.TryParse<RepeatType>(repeatType, true, out var rt) && rt != RepeatType.Custom
                        ? rt
                        : RepeatType.Daily;

                    var safeTitle = title.Length > 100 ? title[..100] : title;
                    var safeDesc = description.Length > 500 ? description[..500] : description;

                    var action = new CoachProposedAction(
                        ActionId: Guid.NewGuid().ToString("N")[..12],
                        ActionType: "create_habit",
                        Title: $"Create habit: {safeTitle}",
                        Description: $"{safeDesc} ({parsedRepeat})",
                        HabitTitle: safeTitle,
                        HabitDescription: safeDesc,
                        RepeatType: parsedRepeat);

                    onToolInvoked?.Invoke(new CoachToolCallRecord(
                        "propose_new_habit",
                        "Proposed new habit",
                        safeTitle));
                    onActionProposed?.Invoke(action);

                    return $"Proposed habit creation card shown to user for '{safeTitle}'. Wait for user confirmation — do NOT claim it has already been created.";
                },
                name: "propose_new_habit",
                description: "Shows a human-in-the-loop confirmation card to create a new habit. Does not modify the database directly.")
        ];
    }
}
