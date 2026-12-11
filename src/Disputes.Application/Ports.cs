using Disputes.Domain;

namespace Disputes.Application;

public interface IDisputeRepository
{
    Task<Dispute?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<Dispute>> ListOverdueCandidatesAsync(DateTime nowUtc, int max, CancellationToken ct);
    void Add(Dispute dispute);
    /// <summary>Saves the aggregate and writes its domain events to the outbox in the same transaction.</summary>
    Task SaveAsync(CancellationToken ct);
}

/// <summary>Publishes integration messages (Service Bus in production).</summary>
public interface IEventPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken ct);
}

public interface IOutbox
{
    Task<IReadOnlyList<OutboxMessage>> PendingAsync(int max, CancellationToken ct);
    Task MarkSentAsync(Guid messageId, DateTime sentAtUtc, CancellationToken ct);
}

public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Type { get; init; }
    public required string Payload { get; init; }
    public required Guid DisputeId { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? SentAtUtc { get; set; }
}
