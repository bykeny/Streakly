using HabitGoalTrackerApp.Models;

namespace HabitGoalTrackerApp.Services.AI;

public interface IHabitCoachService
{
    Task<List<CoachConversation>> GetUserConversationsAsync(string userId, CancellationToken cancellationToken = default);
    Task<CoachConversation?> GetConversationAsync(int conversationId, string userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteConversationAsync(int conversationId, string userId, CancellationToken cancellationToken = default);
    IAsyncEnumerable<CoachStreamEvent> StreamReplyAsync(string userId, int? conversationId, string userMessage, CancellationToken cancellationToken = default);
    Task<(bool Success, string Message)> ExecuteConfirmedActionAsync(string userId, CoachProposedAction action, CancellationToken cancellationToken = default);
}
