using HabitGoalTrackerApp.Data;
using HabitGoalTrackerApp.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace HabitGoalTrackerApp.Services.AI;

public class JournalSemanticSearchService : IJournalSemanticSearchService
{
    private const double RrfConstant = 60.0;

    private readonly ApplicationDbContext _context;
    private readonly IServiceProvider _serviceProvider;
    private readonly IOptions<AiOptions> _aiOptions;
    private readonly ILogger<JournalSemanticSearchService> _logger;

    public JournalSemanticSearchService(
        ApplicationDbContext context,
        IServiceProvider serviceProvider,
        IOptions<AiOptions> aiOptions,
        ILogger<JournalSemanticSearchService> logger)
    {
        _context = context;
        _serviceProvider = serviceProvider;
        _aiOptions = aiOptions;
        _logger = logger;
    }

    public async Task<List<SemanticJournalMatch>> SearchAsync(
        string userId,
        string query,
        int topK = 10,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        topK = Math.Clamp(topK, 1, 25);
        var trimmed = query.Trim();

        // 1. Keyword ranking (strictly scoped to userId)
        var terms = trimmed.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var keywordEntries = await _context.JournalEntries
            .AsNoTracking()
            .Where(j => j.UserId == userId)
            .OrderByDescending(j => j.CreatedAt)
            .ToListAsync(cancellationToken);

        var keywordRanked = keywordEntries
            .Select(j => new
            {
                Entry = j,
                Hits = terms.Count(term =>
                    j.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    j.Content.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (j.Tags != null && j.Tags.Contains(term, StringComparison.OrdinalIgnoreCase)))
            })
            .Where(x => x.Hits > 0)
            .OrderByDescending(x => x.Hits)
            .ThenByDescending(x => x.Entry.CreatedAt)
            .Take(topK * 2)
            .Select(x => x.Entry)
            .ToList();

        // 2. Vector similarity ranking (if embedding generator is configured)
        var vectorRanked = new List<(JournalEntry Entry, double Similarity)>();
        var embeddingGenerator = _serviceProvider.GetService<IEmbeddingGenerator<string, Embedding<float>>>();

        if (embeddingGenerator != null)
        {
            try
            {
                var targetDims = _aiOptions.Value.EmbeddingDimensions;
                var embeddingResult = await embeddingGenerator.GenerateAsync(
                    [trimmed],
                    new EmbeddingGenerationOptions { Dimensions = targetDims },
                    cancellationToken);

                var queryArray = embeddingResult.FirstOrDefault()?.Vector.ToArray();
                if (queryArray != null && queryArray.Length > 0)
                {
                    var normalizedQuery = JournalEmbeddingWorker.NormalizeVectorDimensions(queryArray, targetDims, _logger);
                    var queryVector = new Vector(normalizedQuery);

                    if (!_context.Database.IsInMemory())
                    {
                        var pgMatches = await _context.JournalEntries
                            .AsNoTracking()
                            .Where(j => j.UserId == userId && j.Embedding != null)
                            .Select(j => new
                            {
                                Entry = j,
                                Distance = j.Embedding!.CosineDistance(queryVector)
                            })
                            .OrderBy(x => x.Distance)
                            .Take(topK * 2)
                            .ToListAsync(cancellationToken);

                        vectorRanked = pgMatches
                            .Select(x => (x.Entry, Similarity: Math.Clamp(1.0 - x.Distance, 0.0, 1.0)))
                            .ToList();
                    }
                    else
                    {
                        var withVectors = keywordEntries.Where(j => j.Embedding != null).ToList();
                        vectorRanked = withVectors
                            .Select(j => (Entry: j, Similarity: CosineSimilarity(normalizedQuery, j.Embedding!.ToArray())))
                            .OrderByDescending(x => x.Similarity)
                            .Take(topK * 2)
                            .ToList();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Semantic vector search failed for user {UserId}; falling back to keyword results.", userId);
            }
        }

        // 3. Fuse rankings using Reciprocal Rank Fusion (RRF)
        var scores = new Dictionary<int, (JournalEntry Entry, double RrfScore, double Similarity, bool Semantic)>();

        for (var i = 0; i < keywordRanked.Count; i++)
        {
            var entry = keywordRanked[i];
            var contrib = 1.0 / (RrfConstant + i + 1);
            scores[entry.Id] = (entry, contrib, 0.0, false);
        }

        for (var i = 0; i < vectorRanked.Count; i++)
        {
            var (entry, sim) = vectorRanked[i];
            var contrib = 1.0 / (RrfConstant + i + 1);

            if (scores.TryGetValue(entry.Id, out var existing))
            {
                scores[entry.Id] = (entry, existing.RrfScore + contrib, sim, true);
            }
            else
            {
                scores[entry.Id] = (entry, contrib, sim, true);
            }
        }

        return scores.Values
            .OrderByDescending(x => x.RrfScore)
            .ThenByDescending(x => x.Similarity)
            .Take(topK)
            .Select(x => new SemanticJournalMatch(
                x.Entry.Id,
                x.Entry.Title,
                x.Entry.Content.Length <= 150 ? x.Entry.Content : x.Entry.Content[..150] + "...",
                x.Entry.CreatedAt,
                x.Entry.Mood,
                x.Entry.GetMoodEmoji(),
                x.Entry.GetMoodColor(),
                x.Entry.GetTags(),
                x.Entry.IsFavorite,
                x.Entry.Content.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Length,
                Math.Round(x.Similarity, 3),
                x.Semantic))
            .ToList();
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) return 0;

        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom > 1e-9 ? Math.Clamp(dot / denom, 0.0, 1.0) : 0.0;
    }
}
