# Architecture

## Overview

```mermaid
flowchart LR
  P[Patient] --> W[Angular app]
  A[Admin] --> W
  C[Clinician] --> W
  V[Reviewer] --> R[React demo renderer]
  W --> G[Reverse proxy / CDN]
  R --> G
  G --> API[ASP.NET Core API<br/>1..n instances]
  API --> DB[(PostgreSQL)]
  J[Cleanup] --> DB
  API --> X[RxNorm API]
  API --> H[Health record<br/>simulated]
  API -. telemetry .-> O[OpenTelemetry Collector]
```

The backend is a **modular monolith**: one deployable service with clear internal boundaries. The same image also runs the migrations and the cleanup of expired demo workspaces, each as a process of its own. The load and team size do not justify separate services.

## Technology

| Area | Choice |
| --- | --- |
| API | .NET 10, ASP.NET Core minimal APIs, EF Core |
| Database | PostgreSQL, with `jsonb` for definitions and answers |
| Main client | Angular, TypeScript, signals |
| Second client | React, renderer only, at `/react/` |
| Telemetry | OpenTelemetry; Prometheus, Loki, Tempo, and Grafana locally |
| Delivery | Docker, Docker Compose, GitHub Actions |

## Repository layout

This is the target layout. Folders appear in the phase that needs them.

```text
api/
  src/Host/              startup, middleware, configuration
  src/Modules/           Forms, Intake, Access, Audit, Integrations
  src/Simulator/         fake external services with failure modes
  src/FormEngine/        C# rules, no web or database dependency
  tests/
web/                     npm workspaces
  apps/clinic/           Angular: intake, studio, summary (lazy routes)
  apps/react-demo/       React: the same forms, on one page
  packages/form-engine/  TypeScript rules, no framework dependency
  packages/form-view/    texts, options, and errors that both clients share, and the theme
  packages/api-client/   types generated from OpenAPI
  e2e/                   Playwright tests against the full system
contracts/
  form-definition.schema.json
  fixtures/              cases run by both engines
  openapi.json
compose.yaml             the full system on one machine
deploy/                  database roles, dashboards, alert rules, and the server
scripts/                 repository checks
load/                    k6 load tests
docs/
```

One repository lets a contract change update both engines, both clients, and the fixtures in one pull request. CI runs only the jobs affected by the changed paths; a change in `contracts/` runs all of them.

## Backend modules

| Module | Owns |
| --- | --- |
| **Forms** | Forms, shared sections, drafts, versions, active version |
| **Intake** | Patient sessions, responses, flags, reviews |
| **Access** | Workspaces, staff, roles, limits of the public demo |
| **Audit** | Append-only audit entries |
| **Integrations** | External clients, lookup cache, deliveries, delivery worker |

Each module has its own database schema and exposes a small internal interface. A module does not query another module's tables; an architecture test enforces this. Modules share one transaction when consistency needs it, for example a submission with its flags, audit entry, and delivery.

## Data model

```mermaid
erDiagram
  WORKSPACE ||--o{ FORM : has
  WORKSPACE ||--o{ SECTION : has
  FORM ||--o| FORM_DRAFT : edits
  FORM ||--o{ FORM_VERSION : publishes
  FORM |o--o| FORM_VERSION : "active version"
  SECTION ||--o{ SECTION_VERSION : publishes
  FORM_VERSION }o--o{ SECTION_VERSION : "built from"
  FORM_VERSION ||--o{ RESPONSE : "answered by"
  RESPONSE ||--o{ FLAG : raises
  RESPONSE ||--o| DELIVERY : "sent by"
  WORKSPACE ||--o{ AUDIT_ENTRY : records
```

| Table | Important columns |
| --- | --- |
| `form` | `id`, `workspace_id`, `slug`, `active_version_id` |
| `form_draft`, `section_draft` | owner ID, `workspace_id`, `title`, `item` (jsonb), `revision` |
| `form_version` | `id`, `form_id`, `number`, `definition` (jsonb), `source_item` (jsonb), `content_hash`, `published_at`, `published_by` |
| `section_version` | `id`, `section_id`, `number`, `title`, `item` (jsonb), `published_at`, `published_by` |
| `form_version_section` | `form_version_id`, `section_version_id` |
| `staff`, `staff_session` | `workspace_id`, `email`, `role`, `password_hash`; `token_hash`, `staff_id`, `expires_at` |
| `response` | `id`, `workspace_id`, `form_version_id`, `answers` (jsonb), `revision`, `started_at`, `submitted_at`, `reviewed_at`, `reviewed_by` |
| `patient_session` | `token_hash`, `workspace_id`, `response_id`, `expires_at` |
| `flag` | `response_id`, `position`, `link_id`, `severity`, `message` |
| `delivery` | `id`, `workspace_id`, `response_id`, `status`, `attempts`, `next_attempt_at` (also the end of a lease), `lease_id`, `last_error_code`, `external_id`, `trace_parent` |
| `lookup_cache` | `source`, `query`, `results` (jsonb), `expires_at` |
| `simulator_mode` | `workspace_id`, `service`, `mode`. Only for the demo |
| `audit_entry` | `id`, `workspace_id`, `staff_id`, `staff_name`, `action`, `target_id`, `slug`, `version`, `occurred_at`, `trace_id` |

`definition` is what clients get. `source_item` is the same content before the shared sections were inserted, so a bulk publish can replace one section. Every workspace-owned table carries `workspace_id`. The lookup cache is shared, because it holds public medication names and no link to a patient.

## Key flows

### Publish and rollback

1. The server replaces section references with the content of the pinned section versions.
2. It validates the complete form: the shape and the rules between items.
3. It stores the complete result as a new immutable `form_version`.
4. It moves `active_version_id` to the new version, in the same transaction. The audit entry is part of it.

Rollback only moves `active_version_id`. No version is edited or deleted.

Publishing a shared section does not silently change any form. The admin sees the affected forms and can publish new versions for all of them in one transaction. If one form is invalid, none is published. Each new version starts from the active version, not from the draft, so unfinished work stays unpublished. The draft gets the new section too.

The seeded forms come with the system. After an admin publishes a version of one, a later release no longer changes it. A release also keeps an older version active when an admin chose it.

### Fill and submit

1. The client starts a response. The server pins the active form version.
2. The client downloads that version by ID and renders it.
3. After a short pause in typing, the client saves the full answer document with its last known revision.
4. The server checks types, options, and visibility, then stores the answers and increases the revision. Missing required answers are allowed in a draft.
5. On submit, the server runs full validation, calculates flags, locks the response, and records a delivery.
6. A background worker sends the response to the health record system. See [Integrations](12-integrations.md).

The browser evaluates rules for quick feedback. **The server decides.**

### The patient client

- The **renderer** (`renderer/`) draws any definition. It knows nothing about the API, so the studio preview can use it too.
- The **session** (`intake/`) loads, saves, and submits. It waits 2 seconds after the last change, runs one save at a time, and saves at once when the patient hides or leaves the page. A request without a reply counts as failed after 15 seconds.
- Answers to questions that no longer apply stay in memory, so they return when the patient changes back. They are never sent.

### The studio

- The **text of the draft is the only state** (`admin/studio/`). The editor, the preview, and the comparison read the items from that JSON, and each change writes it. So the views always agree, and a save sends exactly what the JSON view shows.
- The studio shows a draft only when it understands **every** field in it. Any other draft opens in the JSON view, with the reason, so an admin never publishes something that the page hides.
- The **preview** gives the draft to the same renderer and the same rule engine as the patient form. It keeps its answers while the form changes, and sends nothing. A shared section comes from its published version.
- The **server decides** what is a problem. The page puts each problem beside its item and turns the code into a sentence.
- The **comparison** uses the version that patients get now, as its author published it, with references to shared sections.
- An item gets its ID from its text when it is created. The ID and the type never change in the studio, because answers and conditions depend on them.

## Failure behaviour

| Failure | Behaviour |
| --- | --- |
| Save fails | The client keeps answers in memory, retries with increasing delays, and shows "Not saved". |
| Save succeeds, but its reply is lost | The retry gets 412. The client finds its own answers on the server and continues from there. |
| The session ends | The client says that the form is closed and offers a new start. |
| Response open in two tabs | The older revision gets 412. The client reloads the saved answers and tells the patient. |
| Submit is sent twice | The second request returns the first result. |
| Database is unavailable | Readiness fails and the API returns 503. No save is confirmed. |
| Medication search is down | The patient enters free text. |
| Health record system is down | Submission succeeds; the delivery is retried. |
| Client does not know a type | It shows a fallback for that item; the rest of the form works. |
