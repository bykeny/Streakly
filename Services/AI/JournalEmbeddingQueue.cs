using System.Threading.Channels;

namespace HabitGoalTrackerApp.Services.AI;

public interface IJournalEmbeddingQueue
{
    ValueTask EnqueueAsync(int journalEntryId, CancellationToken cancellationToken = default);
    IAsyncEnumerable<int> DequeueAllAsync(CancellationToken cancellationToken);
}

public sealed class JournalEmbeddingQueue : IJournalEmbeddingQueue
{
    private readonly Channel<int> _channel = Channel.CreateBounded<int>(new BoundedChannelOptions(500)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });

    public ValueTask EnqueueAsync(int journalEntryId, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(journalEntryId, cancellationToken);

    public IAsyncEnumerable<int> DequeueAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
