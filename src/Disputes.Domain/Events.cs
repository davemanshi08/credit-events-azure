namespace Disputes.Domain;

public interface IDomainEvent
{
    Guid DisputeId { get; }
}

public sealed record DisputeOpened(Guid DisputeId, string ConsumerId, string Furnisher, DisputeReason Reason, DateTime DueByUtc) : IDomainEvent;
public sealed record InvestigationStarted(Guid DisputeId, DateTime AtUtc) : IDomainEvent;
public sealed record DisputeResolved(Guid DisputeId, Outcome Outcome, DateTime AtUtc) : IDomainEvent;
public sealed record DisputeRejected(Guid DisputeId, string Why, DateTime AtUtc) : IDomainEvent;
public sealed record DisputeEscalated(Guid DisputeId, DateTime DueByUtc, DateTime AtUtc) : IDomainEvent;
