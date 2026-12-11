using Disputes.Application;
using Disputes.Domain;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Disputes.Tests;

public class ApplicationTests
{
    private sealed class InMemoryRepo : IDisputeRepository, IOutbox
    {
        public List<Dispute> Items { get; } = [];
        public List<OutboxMessage> Messages { get; } = [];
        public Task<Dispute?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(d => d.Id == id));
        public Task<IReadOnlyList<Dispute>> ListOverdueCandidatesAsync(DateTime nowUtc, int max, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Dispute>>(Items.Where(d => d.DueByUtc <= nowUtc).Take(max).ToList());
        public void Add(Dispute dispute) => Items.Add(dispute);
        public Task SaveAsync(CancellationToken ct)
        {
            // Mirrors DisputesDbContext.SaveChangesAsync: events → outbox, then cleared.
            foreach (var d in Items)
            {
                Messages.AddRange(d.DomainEvents.Select(e => new OutboxMessage { Type = e.GetType().Name, Payload = "{}", DisputeId = e.DisputeId }));
                d.ClearEvents();
            }
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<OutboxMessage>> PendingAsync(int max, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<OutboxMessage>>(Messages.Where(m => m.SentAtUtc is null).Take(max).ToList());
        public Task MarkSentAsync(Guid id, DateTime at, CancellationToken ct) { Messages.Single(m => m.Id == id).SentAtUtc = at; return Task.CompletedTask; }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<string> Published { get; } = [];
        public Task PublishAsync(OutboxMessage m, CancellationToken ct) { Published.Add(m.Type); return Task.CompletedTask; }
    }

    private static OpenDisputeCommand Cmd => new("c-1", "Acme Bank", "4417", DisputeReason.NotMine, "Never opened this account.");

    [Fact]
    public async Task Sla_sweep_escalates_overdue_disputes_and_relay_publishes_events_once()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var repo = new InMemoryRepo();
        var commands = new DisputeCommands(repo, clock);
        var publisher = new RecordingPublisher();
        var relay = new OutboxRelay(repo, publisher, clock);

        await commands.OpenAsync(Cmd, default);
        clock.Advance(TimeSpan.FromDays(31));
        Assert.Equal(1, await commands.EscalateOverdueAsync(default));
        Assert.Equal(0, await commands.EscalateOverdueAsync(default));

        Assert.Equal(2, await relay.RelayAsync(default));
        Assert.Equal(0, await relay.RelayAsync(default));
        Assert.Equal(new[] { "DisputeOpened", "DisputeEscalated" }, publisher.Published);
    }

    [Fact]
    public async Task Unknown_dispute_returns_null()
        => Assert.Null(await new DisputeCommands(new InMemoryRepo(), TimeProvider.System).StartInvestigationAsync(Guid.NewGuid(), default));

    [Theory]
    [InlineData("https://st.blob.core.windows.net/evidence/3f2504e0-4f89-11d3-9a0c-0305e82c3301/id.pdf", true)]
    [InlineData("https://st.blob.core.windows.net/other/3f2504e0-4f89-11d3-9a0c-0305e82c3301/id.pdf", false)]
    [InlineData("https://st.blob.core.windows.net/evidence/not-a-guid/id.pdf", false)]
    [InlineData("not a url", false)]
    public void Evidence_path_parsing(string url, bool ok) => Assert.Equal(ok, EvidencePath.TryGetDisputeId(url, out _));
}
