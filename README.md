# Credit Dispute Events on Azure

Event-driven consumer credit-dispute workflow: **.NET 8, Azure Functions (isolated), Service Bus, Event Grid, SQL Server, Bicep, Azure DevOps**, designed with **domain-driven design** and **spec-driven, AI-assisted development**.

```
          REST /api/v1                         Service Bus topic: dispute-events
Client ─────────────► Disputes.Api ──┐         (duplicate detection, sessions per dispute)
                                      ▼                      │
                              SQL: Disputes + Outbox ──► OutboxRelayFunction (timer)
                                      ▲                      │
       SlaEscalationFunction (hourly) ┘                      ▼
                                              NotifyFurnisherFunction (subscription, SQL filter)
Blob upload evidence/{id}/… ─► Event Grid ─► EvidenceUploadedFunction
```

## Highlights

- **DDD**: `Dispute` aggregate owns every rule (30-day SLA, valid transitions, evidence limits); value objects (`ConsumerId`, `TradelineRef` with last-4 only); domain events.
- **Transactional outbox**: events are written in the same SQL transaction as the aggregate and relayed to Service Bus, so nothing is lost or published for a rolled-back change.
- **Reliable messaging**: `MessageId` = outbox id for broker duplicate detection; sessions keep one dispute's events in order; handlers complete or dead-letter explicitly.
- **Idempotent Event Grid handling**: duplicate BlobCreated deliveries don't double-attach evidence.
- **API versioning** via `/api/v1`, ProblemDetails with 422 for domain-rule violations.
- **Security**: managed identity everywhere (Service Bus local auth disabled, SQL Entra-only), private blob container, TLS 1.2, RBAC role assignments in Bicep.
- **IaC**: `infra/main.bicep` — Service Bus (topic, session subscription, SQL filter rule), Functions, App Service, SQL, Storage, Event Grid, App Insights.
- **CI/CD**: multi-stage `azure-pipelines.yml` — test with coverage, publish, Bicep validation, `what-if` then deploy.
- **Spec-driven AI workflow**: `specs/disputes.md` acceptance criteria map one-to-one to tests; `AGENTS.md` and `.github/copilot-instructions.md` are the agent instruction files.

## Layout

| Project | Depends on | Purpose |
|---|---|---|
| `Disputes.Domain` | nothing | Aggregate, value objects, domain events |
| `Disputes.Application` | Domain | Use cases, ports, outbox relay |
| `Disputes.Infrastructure` | Application | EF Core + outbox, Service Bus publisher |
| `Disputes.Api` | Infrastructure | Minimal API, v1 |
| `Disputes.Functions` | Infrastructure | Timer, Service Bus and Event Grid triggers |
| `tests/Disputes.Tests` | Application | xUnit, one test per acceptance criterion |

## Run locally

```bash
docker run -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Your_strong_password1 -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest
dotnet test
dotnet run --project src/Disputes.Api      # /swagger
```

Deploy: `az deployment group create -g <rg> -f infra/main.bicep -p env=dev sqlAdminGroupObjectId=<group-id>` (deploy the Functions code once before the Event Grid subscription can bind to it).

## How this was built

Portfolio project built with AI pair-programming (Claude) using the spec → test → implement loop described in `AGENTS.md`; I reviewed each design choice.
