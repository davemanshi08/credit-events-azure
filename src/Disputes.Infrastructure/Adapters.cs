using Azure.Messaging.ServiceBus;
using Disputes.Application;
using Disputes.Domain;
using Microsoft.EntityFrameworkCore;

namespace Disputes.Infrastructure;

public sealed class DisputeRepository(DisputesDbContext db) : IDisputeRepository
{
    public Task<Dispute?> GetAsync(Guid id, CancellationToken ct) =>
        db.Disputes.Include(d => d.Evidence).FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task<IReadOnlyList<Dispute>> ListOverdueCandidatesAsync(DateTime nowUtc, int max, CancellationToken ct) =>
        await db.Disputes
            .Where(d => (d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderInvestigation) && d.DueByUtc <= nowUtc)
            .OrderBy(d => d.DueByUtc).Take(max).ToListAsync(ct);

    public void Add(Dispute dispute) => db.Disputes.Add(dispute);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}

public sealed class EfOutbox(DisputesDbContext db) : IOutbox
{
    public async Task<IReadOnlyList<OutboxMessage>> PendingAsync(int max, CancellationToken ct) =>
        await db.Outbox.Where(m => m.SentAtUtc == null).OrderBy(m => m.CreatedAtUtc).Take(max).ToListAsync(ct);

    public async Task MarkSentAsync(Guid messageId, DateTime sentAtUtc, CancellationToken ct)
    {
        var m = await db.Outbox.FindAsync([messageId], ct);
        if (m is null) return;
        m.SentAtUtc = sentAtUtc;
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Publishes to the "dispute-events" topic. MessageId = outbox id enables broker-side duplicate detection.</summary>
public sealed class ServiceBusEventPublisher(ServiceBusSender sender) : IEventPublisher
{
    public Task PublishAsync(OutboxMessage m, CancellationToken ct) =>
        sender.SendMessageAsync(new ServiceBusMessage(m.Payload)
        {
            MessageId = m.Id.ToString(),
            Subject = m.Type,
            ContentType = "application/json",
            SessionId = m.DisputeId.ToString(), // keeps each dispute's events in order
            ApplicationProperties = { ["eventType"] = m.Type },
        }, ct);
}
