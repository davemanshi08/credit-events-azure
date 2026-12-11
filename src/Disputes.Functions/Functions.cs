using System.Text.Json;
using Azure.Messaging.EventGrid;
using Azure.Messaging.ServiceBus;
using Disputes.Application;
using Disputes.Domain;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Disputes.Functions;

public sealed class OutboxRelayFunction(OutboxRelay relay, ILogger<OutboxRelayFunction> log)
{
    /// <summary>Every 30 seconds, push committed domain events to Service Bus.</summary>
    [Function(nameof(OutboxRelayFunction))]
    public async Task Run([TimerTrigger("*/30 * * * * *")] TimerInfo timer, CancellationToken ct)
    {
        var sent = await relay.RelayAsync(ct);
        if (sent > 0) log.LogInformation("Relayed {Count} outbox messages", sent);
    }
}

public sealed class SlaEscalationFunction(DisputeCommands commands, ILogger<SlaEscalationFunction> log)
{
    /// <summary>Hourly sweep: disputes past the 30-day window are escalated (raises DisputeEscalated).</summary>
    [Function(nameof(SlaEscalationFunction))]
    public async Task Run([TimerTrigger("0 5 * * * *")] TimerInfo timer, CancellationToken ct)
    {
        var escalated = await commands.EscalateOverdueAsync(ct);
        if (escalated > 0) log.LogWarning("Escalated {Count} overdue disputes", escalated);
    }
}

public sealed class NotifyFurnisherFunction(ILogger<NotifyFurnisherFunction> log)
{
    /// <summary>
    /// Subscriber on the "furnisher-notifications" subscription (SQL filter: eventType = 'DisputeOpened').
    /// Session-enabled so one dispute's events are processed in order. Failures retry, then dead-letter.
    /// </summary>
    [Function(nameof(NotifyFurnisherFunction))]
    public async Task Run(
        [ServiceBusTrigger("dispute-events", "furnisher-notifications", Connection = "ServiceBus", IsSessionsEnabled = true)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken ct)
    {
        DisputeOpened? opened;
        try { opened = message.Body.ToObjectFromJson<DisputeOpened>(); }
        catch (JsonException)
        {
            await actions.DeadLetterMessageAsync(message, deadLetterReason: "InvalidPayload", cancellationToken: ct);
            return;
        }

        // Real system: call the furnisher's e-OSCAR/ACDV endpoint. Here we log the hand-off.
        log.LogInformation("Notify {Furnisher} of dispute {DisputeId} ({Reason}), respond by {Due:u}",
            opened!.Furnisher, opened.DisputeId, opened.Reason, opened.DueByUtc);
        await actions.CompleteMessageAsync(message, ct);
    }
}

public sealed class EvidenceUploadedFunction(DisputeCommands commands, ILogger<EvidenceUploadedFunction> log)
{
    /// <summary>
    /// Event Grid "BlobCreated" for the evidence container. Blob path convention: evidence/{disputeId}/{file}.
    /// Attaching is idempotent because Event Grid delivers at least once.
    /// </summary>
    [Function(nameof(EvidenceUploadedFunction))]
    public async Task Run([EventGridTrigger] EventGridEvent ev, CancellationToken ct)
    {
        if (ev.EventType != "Microsoft.Storage.BlobCreated") return;
        var data = ev.Data.ToObjectFromJson<BlobCreated>()!;
        if (!EvidencePath.TryGetDisputeId(data.Url, out var disputeId))
        {
            log.LogWarning("Ignoring blob outside evidence/{{disputeId}}/: {Url}", data.Url);
            return;
        }
        var result = await commands.AttachEvidenceAsync(disputeId, data.Url, data.ContentType, ct);
        if (result is null) log.LogWarning("Evidence for unknown dispute {DisputeId}", disputeId);
    }

    private sealed record BlobCreated(string Url, string ContentType);
}
