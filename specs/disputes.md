# Spec: consumer credit disputes

Status: implemented · Owner: Manshi Dave · Tests: `tests/Disputes.Tests/DisputeTests.cs` (one test per AC)

## Context
A consumer can dispute a tradeline on their credit report. The bureau must notify the data furnisher, investigate, and close the dispute within 30 days, or escalate it.

## Acceptance criteria
- **AC-1** Opening a dispute sets status `Open`, a due date 30 days out, and publishes `DisputeOpened`.
- **AC-2** Only the last four digits of an account number are accepted or stored.
- **AC-3** `Open → UnderInvestigation → Resolved(outcome)` is the happy path; each step publishes an event.
- **AC-4** A dispute can't be resolved before an investigation starts (422).
- **AC-5** A dispute still open at its due date is escalated exactly once by the hourly sweep; an escalated dispute can still be resolved.
- **AC-6** Evidence uploads are attached once even if Event Grid delivers the event twice.
- **AC-7** Evidence can't be added after a dispute is resolved or rejected.

## Non-functional
- Events are published at-least-once via a transactional outbox; consumers de-duplicate on `MessageId`.
- Per-dispute ordering via Service Bus sessions (`SessionId = disputeId`).
- No secrets in config: managed identity for Service Bus, SQL (Entra-only auth) and Storage.
- PII: no full account numbers, statement capped at 2000 chars.

## Out of scope
Consumer authentication, furnisher integration (logged only), UI.
