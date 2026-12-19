---
name: feature-workflow
description: Use when starting, continuing or finishing any feature in this repo. Drives spec → approval → plan + tasks → approval → tests-first implementation → verification → read-only review, with one file per feature in docs/features/.
---

# Feature workflow

Every feature lives in ONE file: `docs/features/<NN>-<slug>.md`, created from
`templates/feature.md` (NN = next free two-digit number). That file is the single source of
truth for scope, plan, progress and verification. Keep its `Status:` line current.

## The invariant (from CLAUDE.md)

> A ServiceBay or a Technician can never hold two non-cancelled appointments whose
> `[start_at, end_at)` intervals overlap.

It MUST be enforced by PostgreSQL exclusion constraints (ADR 0001), not only by application
checks. Any plan that touches booking, rescheduling or cancellation must say how the constraints
stay in place. A plan that relies on an application-side check alone is wrong: stop and fix it.

## Gates

Approval means the user explicitly approves (e.g. "approved", "yes, go ahead").
Silence, questions or partial comments are NOT approval.

### a. Spec → STOP
1. Create the feature file from the template; fill in **Spec** only:
   requirement in the user's words, assumptions, out-of-scope items, and numbered,
   testable acceptance criteria `AC-1`, `AC-2`, ... (each one observable from a test).
2. Present it and **stop**. Do not draft the plan yet.

### b. Plan + Tasks → STOP
1. Fill in **Plan**: approach, affected layers and files, data/schema changes (migrations),
   risks, and which ADR(s) apply.
2. Fill in **Tasks**: a checklist of small steps, each roughly one commit, each listing the
   ACs it covers. Every AC must be covered by at least one task.
3. Present it and **stop**. Write no code before approval.

### c. Per task (in order)
1. Write the failing tests first using the `write-tests` skill; test names reference AC ids.
   Run them and confirm they fail for the expected reason.
2. Implement the minimum to make them pass, respecting the layers
   Domain → Application → Infrastructure → Api (Domain has no framework dependencies).
3. Run `dotnet build` and `dotnet test`. If anything fails, fix it or report it — never
   tick a task with a red build or failing tests.
4. Tick the task in the feature file.
5. Propose a Conventional Commits message (e.g. `feat(booking): reject overlapping bay slots`).
   **Do not commit** unless the user says so.

### d. Review and verification
1. Run `dotnet build`, then `dotnet test` for both the UnitTests and IntegrationTests projects.
2. Invoke the `reviewer` agent and pass it: the feature file path, the list of changed files,
   and the full build and test output. The reviewer cannot run commands; it judges only what
   it reads and what you give it.
3. Present its findings table to the user unchanged.
4. Fix **only** the findings the user approves; re-run build and tests after the fixes.
5. Fill in **Verification**: commands run, results (passed/failed/skipped counts), the
   reviewer verdict, and open issues (including findings the user chose not to fix).
6. Set `Status: Done` only after the user's final decision.

## Rules

- **No silent scope changes.** If the Spec turns out to be wrong or incomplete during
  planning or implementation, stop, explain the gap, and ask. Update the Spec (and re-approve)
  before continuing.
- **Trade-offs are the user's call.** When a decision has real trade-offs, present 2–3 options
  with pros/cons and a recommendation, then wait. Record significant decisions as a new
  `docs/adr/NNNN-<slug>.md` (Context, Options, Decision, Consequences).
- **Respect CLAUDE.md:** UTC `timestamptz`, half-open intervals, RFC 7807 ProblemDetails,
  409 for booking conflicts, `Idempotency-Key` on `POST /appointments`, no MediatR/event bus
  without an ADR.
- **Log AI mistakes.** When the user corrects you, or you catch your own mistake that would
  have shipped, add an entry to `docs/ai-log.md` (what happened, how it was caught, the fix).
- **Report honestly.** If a step was skipped or a command failed, say so with the output.
