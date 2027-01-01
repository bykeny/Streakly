using System.Security.Claims;
using HabitGoalTrackerApp.Services.AI;
using HabitGoalTrackerApp.Services.Implementation;
using HabitGoalTrackerApp.Services.Interfaces;
using HabitGoalTrackerApp.Services.ML;

namespace HabitGoalTrackerApp.Endpoints;

public static class ApiV1Endpoints
{
    public static IEndpointRouteBuilder MapStreaklyApiV1(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1")
            .RequireAuthorization("ApiAccess");

        group.MapGet("/habits", async (
            ClaimsPrincipal user,
            IHabitService habitService,
            TimeProvider timeProvider) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var today = StreakCalculator.GetUserLocalToday(timeProvider);
            var habits = (await habitService.GetUserHabitsAsync(userId))
                .Select(h => new
                {
                    h.Id,
                    h.Title,
                    h.Description,
                    h.Color,
                    h.IsActive,
                    RepeatType = h.RepeatType.ToString(),
                    Schedule = h.GetRepeatScheduleDisplay(),
                    IsScheduledToday = h.IsScheduledForDate(today),
                    IsCompletedToday = h.Completions.Any(c => c.CompletedDate.Date == today),
                    CurrentStreak = StreakCalculator.CalculateHabitStreak(h, today)
                })
                .ToList();

            return Results.Ok(habits);
        })
        .WithName("GetHabitsV1")
        .WithTags("Habits");

        group.MapPost("/habits/{id:int}/complete", async (
            int id,
            DateTime? date,
            ClaimsPrincipal user,
            IHabitService habitService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var ok = await habitService.MarkHabitCompleteAsync(id, userId, date);
            return ok ? Results.Ok(new { success = true, habitId = id }) : Results.NotFound();
        })
        .RequireAuthorization("ApiWrite")
        .WithName("CompleteHabitV1")
        .WithTags("Habits");

        group.MapDelete("/habits/{id:int}/complete", async (
            int id,
            DateTime? date,
            ClaimsPrincipal user,
            IHabitService habitService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var ok = await habitService.UnmarkHabitCompleteAsync(id, userId, date);
            return ok ? Results.Ok(new { success = true, habitId = id }) : Results.NotFound();
        })
        .RequireAuthorization("ApiWrite")
        .WithName("UncompleteHabitV1")
        .WithTags("Habits");

        group.MapGet("/goals", async (
            ClaimsPrincipal user,
            IGoalService goalService,
            IGoalForecastService forecastService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var goals = (await goalService.GetUserGoalsAsync(userId))
                .Select(g => new
                {
                    g.Id,
                    g.Title,
                    g.CurrentValue,
                    g.TargetValue,
                    g.Unit,
                    Category = g.GetCategoryDisplay(),
                    g.ProgressPercentage,
                    g.IsCompleted,
                    TargetDate = g.TargetDate?.ToString("yyyy-MM-dd"),
                    Forecast = forecastService.ForecastGoal(g)
                })
                .ToList();

            return Results.Ok(goals);
        })
        .WithName("GetGoalsV1")
        .WithTags("Goals");

        group.MapGet("/ml/risks", async (
            ClaimsPrincipal user,
            IHabitRiskPredictionService riskService,
            CancellationToken ct) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var report = await riskService.GetTodayRiskReportAsync(userId, ct);
            return Results.Ok(report);
        })
        .WithName("GetHabitRisksV1")
        .WithTags("ML & AI");

        group.MapGet("/journal/search", async (
            string q,
            int? topK,
            ClaimsPrincipal user,
            IJournalSemanticSearchService searchService,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q))
            {
                return Results.BadRequest(new { error = "Query parameter 'q' is required." });
            }

            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var results = await searchService.SearchAsync(userId, q, Math.Clamp(topK ?? 10, 1, 25), ct);
            return Results.Ok(results);
        })
        .RequireRateLimiting("ai-endpoints")
        .WithName("SemanticSearchJournalV1")
        .WithTags("Journal");

        group.MapGet("/insights/weekly", async (
            bool? refresh,
            ClaimsPrincipal user,
            IInsightsService insightsService) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var insights = await insightsService.GetWeeklyInsightsAsync(userId, forceRefresh: refresh == true);
            return Results.Ok(insights);
        })
        .RequireRateLimiting("ai-endpoints")
        .WithName("GetWeeklyInsightsV1")
        .WithTags("ML & AI");

        return app;
    }
}
