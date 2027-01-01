using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using HabitGoalTrackerApp.Models;
using HabitGoalTrackerApp.Models.ViewModels;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using ModelContextProtocol.Server;

namespace HabitGoalTrackerApp.Mcp;

[McpServerToolType]
public sealed class StreaklyMcpTools
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IHabitService _habitService;
    private readonly IGoalService _goalService;
    private readonly IJournalService _journalService;
    private readonly IJournalSemanticSearchService _semanticSearch;
    private readonly IHabitRiskPredictionService _riskService;
    private readonly IGoalForecastService _forecastService;
    private readonly IInsightsService _insightsService;
    private readonly TimeProvider _timeProvider;

    public StreaklyMcpTools(
        IHttpContextAccessor httpContextAccessor,
        IHabitService habitService,
        IGoalService goalService,
        IJournalService journalService,
        IJournalSemanticSearchService semanticSearch,
        IHabitRiskPredictionService riskService,
        IGoalForecastService forecastService,
        IInsightsService insightsService,
        TimeProvider timeProvider)
    {
        _httpContextAccessor = httpContextAccessor;
        _habitService = habitService;
        _goalService = goalService;
        _journalService = journalService;
        _semanticSearch = semanticSearch;
        _riskService = riskService;
        _forecastService = forecastService;
        _insightsService = insightsService;
        _timeProvider = timeProvider;
    }

    [McpServerTool(Name = "list_habits")]
    [Description("Lists the authenticated user's active habits, schedule, today's completion status, and current streaks.")]
    public async Task<string> ListHabits()
    {
        var userId = GetAuthenticatedUserId();
        var today = StreakCalculator.GetUserLocalToday(_timeProvider);
        var habits = (await _habitService.GetUserHabitsAsync(userId))
            .Where(h => h.IsActive)
            .Select(h => new
            {
                h.Id,
                h.Title,
                Schedule = h.GetRepeatScheduleDisplay(),
                IsScheduledToday = h.IsScheduledForDate(today),
                CompletedToday = h.Completions.Any(c => c.CompletedDate.Date == today),
                CurrentStreak = StreakCalculator.CalculateHabitStreak(h, today)
            })
            .ToList();

        return JsonSerializer.Serialize(habits);
    }

    [McpServerTool(Name = "log_habit_completion")]
    [Description("Marks one of the authenticated user's habits as completed for today or an optional ISO date (yyyy-MM-dd).")]
    public async Task<string> LogHabitCompletion(
        [Description("Habit ID belonging to the user")] int habitId,
        [Description("Optional completion date in yyyy-MM-dd format (defaults to today UTC)")] string? date = null)
    {
        var userId = GetAuthenticatedUserId();
        DateTime? targetDate = null;
        if (!string.IsNullOrWhiteSpace(date) && DateTime.TryParse(date, out var parsed))
        {
            targetDate = StreakCalculator.NormalizeUtcDate(parsed);
        }

        var success = await _habitService.MarkHabitCompleteAsync(habitId, userId, targetDate);
        return JsonSerializer.Serialize(new
        {
            success,
            habitId,
            date = (targetDate ?? StreakCalculator.GetUserLocalToday(_timeProvider)).ToString("yyyy-MM-dd")
        });
    }

    [McpServerTool(Name = "get_habit_risk_scores")]
    [Description("Runs Streakly's ML.NET skip-risk classifier to predict today's skip probability and model AUC/F1 telemetry.")]
    public async Task<string> GetHabitRiskScores()
    {
        var userId = GetAuthenticatedUserId();
        var report = await _riskService.GetTodayRiskReportAsync(userId);
        return JsonSerializer.Serialize(report);
    }

    [McpServerTool(Name = "get_goal_forecasts")]
    [Description("Returns active goals along with ML.NET SSA time-series completion forecasts and pace status.")]
    public async Task<string> GetGoalForecasts()
    {
        var userId = GetAuthenticatedUserId();
        var goals = (await _goalService.GetUserGoalsAsync(userId))
            .Where(g => !g.IsCompleted)
            .Select(g => new
            {
                g.Id,
                g.Title,
                g.CurrentValue,
                g.TargetValue,
                g.Unit,
                TargetDate = g.TargetDate?.ToString("yyyy-MM-dd"),
                Forecast = _forecastService.ForecastGoal(g)
            })
            .ToList();

        return JsonSerializer.Serialize(goals);
    }

    [McpServerTool(Name = "search_journal_semantically")]
    [Description("Performs hybrid pgvector semantic + keyword search across the authenticated user's journal entries.")]
    public async Task<string> SearchJournalSemantically(
        [Description("Natural language query")] string query,
        [Description("Maximum results (1-15)")] int topK = 5)
    {
        var userId = GetAuthenticatedUserId();
        var results = await _semanticSearch.SearchAsync(userId, query, Math.Clamp(topK, 1, 15));
        return JsonSerializer.Serialize(results);
    }

    [McpServerTool(Name = "create_journal_entry")]
    [Description("Creates a new journal reflection for the authenticated user and queues it for semantic vector embedding.")]
    public async Task<string> CreateJournalEntry(
        [Description("Title of the journal entry")] string title,
        [Description("Body content of the journal entry")] string content,
        [Description("Mood: VerySad, Sad, Neutral, Happy, or VeryHappy")] string mood = "Neutral",
        [Description("Optional comma-separated tags")] string? tags = null)
    {
        var userId = GetAuthenticatedUserId();
        var parsedMood = Enum.TryParse<JournalMood>(mood, true, out var m) ? m : JournalMood.Neutral;

        var entry = await _journalService.CreateJournalEntryAsync(new CreateJournalEntryViewModel
        {
            Title = title,
            Content = content,
            Mood = parsedMood,
            TagsInput = tags
        }, userId);

        return JsonSerializer.Serialize(new { success = true, id = entry.Id, title = entry.Title });
    }

    [McpServerTool(Name = "get_weekly_insights")]
    [Description("Returns Streakly's weekly analytics, ML.NET risk alert, and AI-synthesized insights.")]
    public async Task<string> GetWeeklyInsights()
    {
        var userId = GetAuthenticatedUserId();
        var insights = await _insightsService.GetWeeklyInsightsAsync(userId);
        return JsonSerializer.Serialize(insights);
    }

    private string GetAuthenticatedUserId()
    {
        var userId = _httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            throw new UnauthorizedAccessException("Authenticated user context is required.");
        }

        return userId;
    }
}
