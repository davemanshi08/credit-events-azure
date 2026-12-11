using Disputes.Domain;

namespace Disputes.Application;

public sealed record OpenDisputeCommand(string ConsumerId, string Furnisher, string AccountLast4, DisputeReason Reason, string Statement);
public sealed record DisputeView(Guid Id, string Status, string Reason, string Furnisher, string AccountLast4, DateTime OpenedAtUtc, DateTime DueByUtc, string? Outcome, int EvidenceCount)
{
    public static DisputeView From(Dispute d) => new(d.Id, d.Status.ToString(), d.Reason.ToString(), d.Tradeline.Furnisher,
        d.Tradeline.AccountLast4, d.OpenedAtUtc, d.DueByUtc, d.Outcome?.ToString(), d.Evidence.Count);
}

/// <summary>Application service: orchestrates use cases, owns no business rules.</summary>
public sealed class DisputeCommands(IDisputeRepository repo, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<DisputeView> OpenAsync(OpenDisputeCommand c, CancellationToken ct)
    {
        var d = Dispute.Open(new ConsumerId(c.ConsumerId), new TradelineRef(c.Furnisher, c.AccountLast4), c.Reason, c.Statement, Now);
        repo.Add(d);
        await repo.SaveAsync(ct);
        return DisputeView.From(d);
    }

    public Task<DisputeView?> StartInvestigationAsync(Guid id, CancellationToken ct) => Mutate(id, d => d.StartInvestigation(Now), ct);
    public Task<DisputeView?> ResolveAsync(Guid id, Outcome outcome, CancellationToken ct) => Mutate(id, d => d.Resolve(outcome, Now), ct);
    public Task<DisputeView?> RejectAsync(Guid id, string why, CancellationToken ct) => Mutate(id, d => d.Reject(why, Now), ct);
    public Task<DisputeView?> AttachEvidenceAsync(Guid id, string blobUri, string contentType, CancellationToken ct)
        => Mutate(id, d => d.AttachEvidence(blobUri, contentType, Now), ct);

    public async Task<DisputeView?> GetAsync(Guid id, CancellationToken ct)
        => await repo.GetAsync(id, ct) is { } d ? DisputeView.From(d) : null;

    /// <summary>Run by the SLA timer function. Returns the number escalated.</summary>
    public async Task<int> EscalateOverdueAsync(CancellationToken ct)
    {
        var candidates = await repo.ListOverdueCandidatesAsync(Now, 200, ct);
        var count = candidates.Count(d => d.EscalateIfOverdue(Now));
        if (count > 0) await repo.SaveAsync(ct);
        return count;
    }

    private async Task<DisputeView?> Mutate(Guid id, Action<Dispute> change, CancellationToken ct)
    {
        var d = await repo.GetAsync(id, ct);
        if (d is null) return null;
        change(d);
        await repo.SaveAsync(ct);
        return DisputeView.From(d);
    }
}
