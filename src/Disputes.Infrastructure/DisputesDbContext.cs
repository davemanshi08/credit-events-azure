using System.Text.Json;
using Disputes.Application;
using Disputes.Domain;
using Microsoft.EntityFrameworkCore;

namespace Disputes.Infrastructure;

public sealed class DisputesDbContext(DbContextOptions<DisputesDbContext> options) : DbContext(options)
{
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Dispute>(e =>
        {
            e.ToTable("Disputes");
            e.HasKey(x => x.Id);
            e.Property(x => x.ConsumerId).HasConversion(v => v.Value, v => new ConsumerId(v)).HasMaxLength(36);
            e.OwnsOne(x => x.Tradeline, t =>
            {
                t.Property(p => p.Furnisher).HasColumnName("Furnisher").HasMaxLength(100);
                t.Property(p => p.AccountLast4).HasColumnName("AccountLast4").HasMaxLength(4).IsFixedLength();
            });
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Reason).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Statement).HasMaxLength(2000);
            e.OwnsMany(x => x.Evidence, ev =>
            {
                ev.ToTable("DisputeEvidence");
                ev.WithOwner().HasForeignKey("DisputeId");
                ev.Property<int>("Id");
                ev.HasKey("Id");
                ev.Property(p => p.BlobUri).HasMaxLength(500);
                ev.Property(p => p.ContentType).HasMaxLength(100);
            });
            e.Navigation(x => x.Evidence).HasField("_evidence").UsePropertyAccessMode(PropertyAccessMode.Field);
            e.Ignore(x => x.DomainEvents);
            e.HasIndex(x => new { x.Status, x.DueByUtc }); // SLA sweep
            e.HasIndex(x => x.ConsumerId);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("Outbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasMaxLength(100);
            e.HasIndex(x => x.SentAtUtc).HasFilter("[SentAtUtc] IS NULL");
        });
    }

    /// <summary>Turns domain events into outbox rows so they commit atomically with the aggregate.</summary>
    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var aggregates = ChangeTracker.Entries<Dispute>().Select(e => e.Entity).Where(d => d.DomainEvents.Count > 0).ToList();
        foreach (var d in aggregates)
        {
            foreach (var ev in d.DomainEvents)
                Outbox.Add(new OutboxMessage
                {
                    Type = ev.GetType().Name,
                    Payload = JsonSerializer.Serialize(ev, ev.GetType()),
                    DisputeId = ev.DisputeId,
                    CreatedAtUtc = DateTime.UtcNow,
                });
            d.ClearEvents();
        }
        return await base.SaveChangesAsync(ct);
    }
}
