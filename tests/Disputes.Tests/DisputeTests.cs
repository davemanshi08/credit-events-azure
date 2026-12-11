using Disputes.Domain;
using Xunit;

namespace Disputes.Tests;

/// <summary>Acceptance criteria from specs/disputes.md, one test per AC.</summary>
public class DisputeTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static Dispute NewDispute() => Dispute.Open(new ConsumerId("c-123"), new TradelineRef("Acme Bank", "4417"),
        DisputeReason.IncorrectBalance, "Balance was paid in full in October.", T0);

    [Fact] // AC-1
    public void Opening_sets_30_day_due_date_and_raises_DisputeOpened()
    {
        var d = NewDispute();
        Assert.Equal(DisputeStatus.Open, d.Status);
        Assert.Equal(T0.AddDays(30), d.DueByUtc);
        var ev = Assert.IsType<DisputeOpened>(Assert.Single(d.DomainEvents));
        Assert.Equal("Acme Bank", ev.Furnisher);
    }

    [Theory] // AC-2
    [InlineData("4417-1234")]
    [InlineData("12")]
    [InlineData("abcd")]
    public void Only_last_four_digits_are_accepted(string account)
        => Assert.Throws<DomainException>(() => new TradelineRef("Acme Bank", account));

    [Fact] // AC-3
    public void Happy_path_open_investigate_resolve()
    {
        var d = NewDispute();
        d.StartInvestigation(T0.AddDays(1));
        d.Resolve(Outcome.Corrected, T0.AddDays(5));
        Assert.Equal(DisputeStatus.Resolved, d.Status);
        Assert.Equal(Outcome.Corrected, d.Outcome);
        Assert.IsType<DisputeResolved>(d.DomainEvents[^1]);
    }

    [Fact] // AC-4
    public void Cannot_resolve_without_investigating()
        => Assert.Throws<DomainException>(() => NewDispute().Resolve(Outcome.Deleted, T0));

    [Fact] // AC-5
    public void Escalates_only_once_and_only_after_due_date()
    {
        var d = NewDispute();
        Assert.False(d.EscalateIfOverdue(T0.AddDays(29)));
        Assert.True(d.EscalateIfOverdue(T0.AddDays(30)));
        Assert.False(d.EscalateIfOverdue(T0.AddDays(31)));
        Assert.Equal(DisputeStatus.Escalated, d.Status);
    }

    [Fact] // AC-5b
    public void Escalated_dispute_can_still_be_resolved()
    {
        var d = NewDispute();
        d.EscalateIfOverdue(T0.AddDays(31));
        d.Resolve(Outcome.Deleted, T0.AddDays(32));
        Assert.Equal(DisputeStatus.Resolved, d.Status);
    }

    [Fact] // AC-6
    public void Duplicate_evidence_delivery_is_ignored()
    {
        var d = NewDispute();
        d.AttachEvidence("https://st/evidence/x/a.pdf", "application/pdf", T0);
        d.AttachEvidence("https://st/evidence/x/a.pdf", "application/pdf", T0);
        Assert.Single(d.Evidence);
    }

    [Fact] // AC-7
    public void No_evidence_after_closing()
    {
        var d = NewDispute();
        d.StartInvestigation(T0);
        d.Reject("Account verified with furnisher.", T0);
        Assert.Throws<DomainException>(() => d.AttachEvidence("https://st/evidence/x/b.pdf", "application/pdf", T0));
    }

    [Fact]
    public void Statement_is_required()
        => Assert.Throws<DomainException>(() => Dispute.Open(new ConsumerId("c"), new TradelineRef("A", "1234"), DisputeReason.NotMine, " ", T0));
}
