namespace Disputes.Domain;

public enum DisputeStatus { Open, UnderInvestigation, Resolved, Rejected, Escalated }
public enum DisputeReason { NotMine, IncorrectBalance, IncorrectStatus, Duplicate, IdentityTheft }
public enum Outcome { Corrected, Deleted, Verified }

/// <summary>
/// Aggregate root for a consumer's dispute about a tradeline on their credit report.
/// All state changes go through methods that enforce invariants and raise domain events;
/// nothing outside the aggregate sets Status directly.
/// </summary>
public sealed class Dispute
{
    /// <summary>Regulatory window to investigate before the dispute must be escalated.</summary>
    public static readonly TimeSpan InvestigationWindow = TimeSpan.FromDays(30);

    private readonly List<IDomainEvent> _events = [];
    private readonly List<Evidence> _evidence = [];

    private Dispute() { } // EF Core

    public Guid Id { get; private set; }
    public ConsumerId ConsumerId { get; private set; } = null!;
    public TradelineRef Tradeline { get; private set; } = null!;
    public DisputeReason Reason { get; private set; }
    public string Statement { get; private set; } = "";
    public DisputeStatus Status { get; private set; }
    public DateTime OpenedAtUtc { get; private set; }
    public DateTime DueByUtc { get; private set; }
    public Outcome? Outcome { get; private set; }
    public IReadOnlyList<Evidence> Evidence => _evidence;
    public IReadOnlyList<IDomainEvent> DomainEvents => _events;

    public static Dispute Open(ConsumerId consumer, TradelineRef tradeline, DisputeReason reason, string statement, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(statement) || statement.Length > 2000)
            throw new DomainException("A statement of 1–2000 characters is required.");

        var d = new Dispute
        {
            Id = Guid.NewGuid(),
            ConsumerId = consumer,
            Tradeline = tradeline,
            Reason = reason,
            Statement = statement.Trim(),
            Status = DisputeStatus.Open,
            OpenedAtUtc = nowUtc,
            DueByUtc = nowUtc + InvestigationWindow,
        };
        d._events.Add(new DisputeOpened(d.Id, consumer.Value, tradeline.Furnisher, reason, d.DueByUtc));
        return d;
    }

    public void StartInvestigation(DateTime nowUtc)
    {
        Require(DisputeStatus.Open, "start an investigation");
        Status = DisputeStatus.UnderInvestigation;
        _events.Add(new InvestigationStarted(Id, nowUtc));
    }

    public void AttachEvidence(string blobUri, string contentType, DateTime nowUtc)
    {
        if (Status is DisputeStatus.Resolved or DisputeStatus.Rejected)
            throw new DomainException("Evidence can't be added to a closed dispute.");
        if (_evidence.Count >= 10) throw new DomainException("At most 10 documents per dispute.");
        if (_evidence.Any(e => e.BlobUri == blobUri)) return; // Event Grid can deliver twice: stay idempotent
        _evidence.Add(new Evidence(blobUri, contentType, nowUtc));
    }

    public void Resolve(Outcome outcome, DateTime nowUtc)
    {
        if (Status is not (DisputeStatus.UnderInvestigation or DisputeStatus.Escalated))
            throw new DomainException($"Cannot resolve a dispute that is {Status}.");
        Status = DisputeStatus.Resolved;
        Outcome = outcome;
        _events.Add(new DisputeResolved(Id, outcome, nowUtc));
    }

    public void Reject(string why, DateTime nowUtc)
    {
        Require(DisputeStatus.UnderInvestigation, "reject");
        if (string.IsNullOrWhiteSpace(why)) throw new DomainException("A rejection reason is required.");
        Status = DisputeStatus.Rejected;
        _events.Add(new DisputeRejected(Id, why, nowUtc));
    }

    /// <summary>Called by the SLA timer. Returns true if this dispute was escalated now.</summary>
    public bool EscalateIfOverdue(DateTime nowUtc)
    {
        if (Status is not (DisputeStatus.Open or DisputeStatus.UnderInvestigation) || nowUtc < DueByUtc) return false;
        Status = DisputeStatus.Escalated;
        _events.Add(new DisputeEscalated(Id, DueByUtc, nowUtc));
        return true;
    }

    public void ClearEvents() => _events.Clear();

    private void Require(DisputeStatus expected, string action)
    {
        if (Status != expected) throw new DomainException($"Cannot {action} when the dispute is {Status}.");
    }
}

public sealed record Evidence(string BlobUri, string ContentType, DateTime AddedAtUtc);

public sealed record ConsumerId
{
    public string Value { get; }
    public ConsumerId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 36) throw new DomainException("Invalid consumer id.");
        Value = value;
    }
}

public sealed record TradelineRef
{
    public string Furnisher { get; }
    /// <summary>Only the last four digits are ever stored.</summary>
    public string AccountLast4 { get; }
    public TradelineRef(string furnisher, string accountLast4)
    {
        if (string.IsNullOrWhiteSpace(furnisher)) throw new DomainException("Furnisher is required.");
        if (accountLast4 is not { Length: 4 } || !accountLast4.All(char.IsDigit))
            throw new DomainException("Provide only the last 4 digits of the account.");
        Furnisher = furnisher.Trim();
        AccountLast4 = accountLast4;
    }
}

public sealed class DomainException(string message) : Exception(message);
