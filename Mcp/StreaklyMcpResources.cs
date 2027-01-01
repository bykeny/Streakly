using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;
using ModelContextProtocol.Server;

namespace HabitGoalTrackerApp.Mcp;

[McpServerResourceType]
public sealed class StreaklyMcpResources
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IHabitService _habitService;
    private readonly IHabitRiskPredictionService _riskService;
    private readonly TimeProvider _timeProvider;

    public StreaklyMcpResources(
        IHttpContextAccessor httpContextAccessor,
        IHabitService habitService,
        IHabitRiskPredictionService riskService,
        TimeProvider timeProvider)
    {
        _httpContextAccessor = httpContextAccessor;
        _habitService = habitService;
        _riskService = riskService;
        _timeProvider = timeProvider;
    }

    [McpServerResource(UriTemplate = "streakly://dashboard/today", Name = "Today's Dashboard Summary", MimeType = "application/json")]
    [Description("Live summary of today's scheduled habits, completion progress, and highest ML.NET skip-risk alert.")]
    public async Task<string> GetTodayDashboardSummary()
    {
        var userId = _httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            throw new UnauthorizedAccessException("Authenticated user context is required.");
        }

        var today = StreakCalculator.GetUserLocalToday(_timeProvider);
        var dashboard = await _habitService.GetDashboardDataAsync(userId);
        var riskReport = await _riskService.GetTodayRiskReportAsync(userId);
        var highestRisk = riskReport.Predictions.OrderByDescending(p => p.SkipRiskPercentage).FirstOrDefault();

        return JsonSerializer.Serialize(new
        {
            Date = today.ToString("yyyy-MM-dd"),
            dashboard.TotalHabits,
            dashboard.CompletedTodayCount,
            dashboard.CurrentLongestStreak,
            dashboard.WeeklyCompletionRate,
            ActiveGoalsCount = dashboard.ActiveGoals.Count,
            HighestRiskHabit = highestRisk,
            MlModelAuc = riskReport.Telemetry.Auc
        });
    }
}
