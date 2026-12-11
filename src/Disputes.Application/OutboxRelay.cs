namespace Disputes.Application;

/// <summary>
/// Moves committed outbox rows to the message broker. At-least-once: a crash after publish but
/// before MarkSent re-sends, so consumers de-duplicate on MessageId (Service Bus duplicate detection).
/// </summary>
public sealed class OutboxRelay(IOutbox outbox, IEventPublisher publisher, TimeProvider clock)
{
    public async Task<int> RelayAsync(CancellationToken ct)
    {
        var pending = await outbox.PendingAsync(100, ct);
        foreach (var m in pending)
        {
            await publisher.PublishAsync(m, ct);
            await outbox.MarkSentAsync(m.Id, clock.GetUtcNow().UtcDateTime, ct);
        }
        return pending.Count;
    }
}
