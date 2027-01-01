using HabitGoalTrackerApp.Models;

namespace HabitGoalTrackerApp.Services.AI;

public sealed record CoachToolCallRecord(
    string ToolName,
    string DisplayLabel,
    string Summary);

public sealed record CoachProposedAction(
    string ActionId,
    string ActionType,
    string Title,
    string Description,
    int? HabitId = null,
    string? HabitTitle = null,
    string? HabitDescription = null,
    RepeatType? RepeatType = null);

public sealed record CoachStreamEvent(
    string EventType,
    object Data);
