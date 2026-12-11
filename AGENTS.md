# Instructions for AI coding agents

This repo uses spec-driven development: **read `specs/` first**. Every acceptance criterion has a test named or commented with its AC id.

## Architecture rules (DDD)
- `Disputes.Domain` has **no package references**. Business rules live on the `Dispute` aggregate; state only changes through its methods.
- `Disputes.Application` orchestrates use cases through ports (`IDisputeRepository`, `IOutbox`, `IEventPublisher`). No EF Core, no Azure SDKs here.
- `Disputes.Infrastructure` implements ports. Domain events become outbox rows in `SaveChangesAsync`, never published directly.
- API and Functions are thin adapters.

## Workflow
1. Change or add the AC in `specs/*.md`.
2. Write the failing test referencing the AC.
3. Implement; run `dotnet test`.
4. If infra changes, update `infra/main.bicep` and run `az bicep build`.

## Don'ts
- Don't add connection-string secrets; use managed identity.
- Don't store full account numbers or log statements/PII.
- Don't make Service Bus handlers auto-complete; complete or dead-letter explicitly.
