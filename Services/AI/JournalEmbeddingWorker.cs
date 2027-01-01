using HabitGoalTrackerApp.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;

namespace HabitGoalTrackerApp.Services.AI;

public sealed class JournalEmbeddingWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IJournalEmbeddingQueue _queue;
    private readonly IOptions<AiOptions> _aiOptions;
    private readonly ILogger<JournalEmbeddingWorker> _logger;

    public JournalEmbeddingWorker(
        IServiceScopeFactory scopeFactory,
        IJournalEmbeddingQueue queue,
        IOptions<AiOptions> aiOptions,
        ILogger<JournalEmbeddingWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _queue = queue;
        _aiOptions = aiOptions;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using (var probeScope = _scopeFactory.CreateScope())
        {
            var embeddingGenerator = probeScope.ServiceProvider.GetService<IEmbeddingGenerator<string, Embedding<float>>>();
            if (embeddingGenerator == null)
            {
                _logger.LogInformation("AI embedding provider is not configured; JournalEmbeddingWorker is idle.");
                return;
            }
        }

        // Initial backfill for any existing journal entries without embeddings (e.g., seeded demo entries)
        await EnqueueMissingEmbeddingsAsync(stoppingToken);

        await foreach (var entryId in _queue.DequeueAllAsync(stoppingToken))
        {
            try
            {
                await EmbedEntryAsync(entryId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to generate embedding for journal entry {EntryId}", entryId);
            }
        }
    }

    private async Task EnqueueMissingEmbeddingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var missingIds = await db.JournalEntries
                .AsNoTracking()
                .Where(j => j.Embedding == null)
                .OrderByDescending(j => j.CreatedAt)
                .Take(100)
                .Select(j => j.Id)
                .ToListAsync(cancellationToken);

            foreach (var id in missingIds)
            {
                await _queue.EnqueueAsync(id, cancellationToken);
            }

            if (missingIds.Count > 0)
            {
                _logger.LogInformation("Queued {Count} journal entries for initial embedding backfill.", missingIds.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not run initial journal embedding backfill scan.");
        }
    }

    private async Task EmbedEntryAsync(int entryId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var embeddingGenerator = scope.ServiceProvider.GetService<IEmbeddingGenerator<string, Embedding<float>>>();
        if (embeddingGenerator == null) return;

        var entry = await db.JournalEntries.FirstOrDefaultAsync(j => j.Id == entryId, cancellationToken);
        if (entry == null) return;

        var text = $"{entry.Title}\nMood: {entry.Mood}\nTags: {entry.Tags}\n{entry.Content}";
        var targetDimensions = _aiOptions.Value.EmbeddingDimensions;

        var generated = await embeddingGenerator.GenerateAsync(
            [text],
            new EmbeddingGenerationOptions { Dimensions = targetDimensions },
            cancellationToken);

        var raw = generated.FirstOrDefault()?.Vector.ToArray();
        if (raw == null || raw.Length == 0) return;

        var normalized = NormalizeVectorDimensions(raw, targetDimensions, _logger);
        entry.Embedding = new Vector(normalized);
        entry.EmbeddedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
    }

    public static float[] NormalizeVectorDimensions(float[] raw, int targetDimensions, ILogger? logger = null)
    {
        if (raw.Length == targetDimensions)
        {
            return raw;
        }

        logger?.LogWarning(
            "Embedding model returned {Actual} dimensions instead of configured {Target}; resizing vector.",
            raw.Length, targetDimensions);

        var resized = new float[targetDimensions];
        Array.Copy(raw, resized, Math.Min(raw.Length, targetDimensions));
        return resized;
    }
}
