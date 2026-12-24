# Roadmap

Each phase ends with something that works and can be shown. A phase is complete only when all its exit criteria are met. Size is relative effort, not a date.

**Now:** phases 0 to 5 are complete. Phase 6 is in review.

| Phase | Result | Size | Depends on |
| --- | --- | --- | --- |
| 0 | Agreed documentation | S | – |
| 1 | Walking skeleton | M | 0 |
| 2 | Contract and rule engines | L | 1 |
| 3 | Patient intake: **first usable release** | L | 2 |
| 4 | Versions and publishing: **core idea proven** | L | 3 |
| 5 | Studio | L | 4 |
| 6 | Clinician summary and audit | M | 4 |
| 7 | External integrations | M | 6 |
| 8 | Measured quality | M | 5, 7 |
| 9 | Public demo: **desired end result** | M | 8 |

## Phase 0: Documentation

**Exit criteria**
- The owner approves the scope, requirements, and phases.
- The open decisions needed for phase 1 are closed.

## Phase 1: Walking skeleton

Requirements: NFR-9, NFR-12

**Build:** repository layout, API host, PostgreSQL, Angular shell, Compose, CI, health checks, JSON logs, traces, and Problem Details.

**Exit criteria**
- One command starts the system on a clean machine.
- One page reads one value from the database through the API.
- A forced error shows an ID that finds its log and trace.
- CI passes on a pull request.

## Phase 2: Contract and rule engines

Requirements: NFR-10, NFR-11

**Build:** JSON Schema, shared fixtures, C# engine, TypeScript engine, FHIR conformance notes, and the two seeded forms.

**Exit criteria**
- Both engines pass every evaluation fixture.
- Fixtures cover every operator, question type, and validation rule.
- The open FHIR operator question is resolved.
- Both seeded forms are valid.

## Phase 3: Patient intake

Requirements: INT-1 to INT-10, VER-1, ACC-1, ACC-3, DEM-4, NFR-4, NFR-7, NFR-8

**Build:** read-only seeded forms, patient sessions, the Angular renderer, autosave, review, submission, and basic intake metrics.

**Exit criteria**
- A patient can complete both forms on a phone-sized screen.
- After a page reload, saved answers return.
- A response on an older seeded version can still be completed.
- The marker test and cross-workspace tests pass.
- The bundle limit is enforced in CI.

## Phase 4: Versions and publishing

Requirements: VER-2 to VER-7, ACC-2

**Build:** staff sign-in, drafts, validation, publishing, rollback, shared sections, and bulk publishing. A minimal page or API client is enough to operate it.

**Exit criteria**
- Steps 3, 4, and 6 of the demo story work.
- A new question reaches patients with no deployment.
- The concurrency and bulk-publish tests pass.

## Phase 5: Studio

Requirements: STU-1 to STU-6

**Build:** structured editor, condition editor, live preview, inline problems, version comparison, and JSON view.

**Exit criteria**
- A person who has not seen the project can add a conditional question and publish it.
- The preview uses the same renderer package as the patient form.

## Phase 6: Clinician summary and audit

Requirements: SUM-1 to SUM-5, ACC-4, ACC-5

**Build:** response list, summary, flags, review, FHIR export, and audit pages.

**Exit criteria**
- An old response shows the question text from its own version.
- Each audited action creates exactly one entry.
- The FHIR export passes an independent R4 validator.

Phase 5 is independent of phases 6 and 7, so it can be done before or after them.

## Phase 7: External integrations

Requirements: EXT-1 to EXT-6

**Build:** simulator, medication search with fallback and cache, search question type in both engines, delivery outbox and worker, delivery page, and integration metrics. The alert rules come with the others in phase 8.

**Exit criteria**
- A patient completes a form with both external services down.
- A delivery created during an outage arrives after recovery, with no action and no duplicate.
- Stopping the worker at any point loses no delivery.
- Medication search works against the real RxNorm API within its limits.

## Phase 8: Measured quality

Requirements: NFR-1, NFR-2, NFR-3, NFR-6, NFR-13

**Build:** React renderer, load tests, dashboards, alerts, runbooks, browser error reports, and accessibility fixes.

**Exit criteria**
- Both clients render all seeded forms with no contract change.
- Load test results are published, with the known limit and its cause.
- Each alert has been triggered once on purpose.
- The accessibility checklist is complete.

## Phase 9: Public demo

Requirements: DEM-1 to DEM-3, DEM-5, NFR-5

**Build:** visitor workspaces, role switch, quotas, cleanup, deployment, backups, a guided demo, and the final README with screenshots.

**Exit criteria**
- The complete demo story works on one machine with Docker Compose.
- Expired workspaces are deleted, and a restore has been tested.
- A visitor completes the demo story without help.

## Rules for every phase

- Tests, telemetry, and documentation are part of the work, not a later phase.
- New work outside the requirements goes to a backlog.
- Changes to the contract update the schema, fixtures, both engines, and the document together.
- If a phase is too large, remove **Should** requirements first.

## Later ideas

A filter for responses that nobody has reviewed, filters for the audit log, several languages, offline intake, PDF export, repeating groups, calculated values, more lookup sources, and delivery to a real FHIR server.
