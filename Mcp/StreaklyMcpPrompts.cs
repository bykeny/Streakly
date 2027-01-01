using System.ComponentModel;
using ModelContextProtocol.Server;

namespace HabitGoalTrackerApp.Mcp;

[McpServerPromptType]
public static class StreaklyMcpPrompts
{
    [McpServerPrompt(Name = "weekly_review")]
    [Description("Runs a structured weekly review across habits, ML.NET risk scores, goals, and journal reflections.")]
    public static string WeeklyReview() =>
        """
        Please perform a thorough weekly review of my Streakly data:
        1. Call `get_weekly_insights`, `get_habit_risk_scores`, and `get_goal_forecasts`.
        2. Call `search_journal_semantically` with "stress fatigue energy focus" to check mood themes.
        3. Present: (a) Top win, (b) Biggest risk to watch next week, (c) One concrete adjustment per At-Risk goal.
        """;

    [McpServerPrompt(Name = "streak_rescue")]
    [Description("Identifies today's highest skip-risk habit and creates a concrete 2-minute rescue plan.")]
    public static string StreakRescue() =>
        """
        Help me protect my streaks today:
        1. Call `list_habits` and `get_habit_risk_scores`.
        2. Identify the uncompleted habit scheduled today with the highest skip risk.
        3. Suggest a practical 2-minute "minimum viable version" so I don't break my chain.
        """;
}
