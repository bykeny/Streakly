using HabitGoalTrackerApp.Models;

namespace HabitGoalTrackerApp.Services.AI;

public sealed record SemanticJournalMatch(
    int Id,
    string Title,
    string ContentPreview,
    DateTime CreatedAt,
    JournalMood Mood,
    string MoodEmoji,
    string MoodColor,
    List<string> Tags,
    bool IsFavorite,
    int WordCount,
    double SimilarityScore,
    bool MatchedSemantically);

public interface IJournalSemanticSearchService
{
    Task<List<SemanticJournalMatch>> SearchAsync(string userId, string query, int topK = 10, CancellationToken cancellationToken = default);
}
