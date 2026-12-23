# API

JSON over HTTPS under `/api`. The detailed reference is the generated [OpenAPI document](../contracts/openapi.json), and the client types are generated from it. 

## Endpoints

### Patient

| Method and path | Purpose |
| --- | --- |
| `GET /api/workspace` | Name of the current workspace, and its end in the demo. 204 for a visitor who has none |
| `GET /api/forms` | Active forms of the workspace |
| `GET /api/form-versions/{id}` | One immutable definition |
| `POST /api/responses` | Start a response and create the patient session |
| `GET /api/responses/current` | The patient's own response, or 204 when this browser has none |
| `PUT /api/responses/current/answers` | Save the full answer document |
| `POST /api/responses/current/submit` | Validate and submit |
| `GET /api/lookups/medications?q=` | Search; returns `available: false` when the service cannot answer |

### Staff

| Method and path | Purpose |
| --- | --- |
| `POST /api/staff/session` | Sign in with an email address and a password |
| `GET /api/staff/session` | Name and role, or 204 when nobody is signed in |
| `DELETE /api/staff/session` | Sign out |

### Public demo

These exist only with `Demo:Workspaces`. Without it, they return 404, and everybody shares one workspace.

| Method and path | Purpose |
| --- | --- |
| `POST /api/demo/workspace` | Start a workspace for 24 hours, with forms and three submitted responses. 200 with the current one when the visitor has one |
| `DELETE /api/demo/workspace` | End it now |
| `POST /api/demo/staff-session` | Become the `admin` or the `clinician` without a password. `DELETE /api/staff/session` makes the visitor the patient again |

### Admin

| Method and path | Purpose |
| --- | --- |
| `GET`, `POST /api/admin/forms` | List or create forms |
| `GET`, `PUT /api/admin/forms/{id}/draft` | Read or save a draft |
| `POST /api/admin/forms/{id}/draft/validate` | Check without publishing |
| `POST /api/admin/forms/{id}/versions` | Publish the draft |
| `GET /api/admin/forms/{id}/versions` | Version history |
| `GET /api/admin/forms/{id}/versions/{number}` | The content of one version, as a draft has it |
| `PUT /api/admin/forms/{id}/active-version` | Activate a version (rollback) |
| `/api/admin/sections/...` | The same draft and version operations for shared sections, which have no active version |
| `GET /api/admin/sections/{id}/dependents` | Active forms with an older version of the section |
| `POST /api/admin/sections/{id}/publish-dependents` | Publish all affected forms |
| `GET /api/admin/audit?cursor=&limit=` | Audit log, newest entry first |
| `GET /api/admin/deliveries?status=&cursor=&limit=` | Delivery status and attempts, newest first, without answers |
| `POST /api/admin/deliveries/{id}/retry` | Retry a delivery that needs attention |
| `GET /api/admin/integrations` | The external services with their simulator mode, and the numbers of open deliveries |
| `PUT /api/admin/integrations/{name}/simulator-mode` | Demo only: change the failure mode. 404 without a simulator |

### Clinician

| Method and path | Purpose |
| --- | --- |
| `GET /api/clinic/responses?form=&from=&before=&flag=&cursor=&limit=` | List submitted responses, newest first |
| `GET /api/clinic/responses/{id}` | Read one response: answers, flags, and the ID of its form version |
| `POST /api/clinic/responses/{id}/review` | Mark as reviewed |
| `GET /api/clinic/responses/{id}/fhir` | FHIR export |

### Operations

| Method and path | Purpose |
| --- | --- |
| `GET /health/live` | The process runs |
| `GET /health/ready` | The instance can serve traffic, database included, external services excluded |
| `POST /api/diagnostics/error` | Fails on purpose. Off unless `Diagnostics:Enabled` is true. |
| `POST /api/client-errors` | Error codes and page speed from a browser. No session, no free text. |

## Behaviour

- **Errors** use Problem Details (RFC 9457) with a stable `code` and `traceId`, whatever the client accepts. An error from the proxy (413, 503) has no `traceId`. Validation errors list the `linkId`, and the `formId` in a bulk publish, but never the rejected value.
- **Concurrent edits** use `ETag` and `If-Match`. A missing header returns 428; an old one returns 412. The tag names the response and its revision, so a tab with an earlier form cannot save into a new one.
- **Publishing** needs the revision of the draft, so nobody publishes a change that they have not seen. A draft with the content of the active version returns 409 (`no_changes`), which also stops a double click.
- **Submit and review are idempotent.** The second request returns the existing result and adds no audit entry.
- **Drafts** can be incomplete, and can break a limit, such as a maximum, so that one wrong number does not stop the save of other answers. A wrong type, an unknown option, or an answer to a disabled question is rejected at once.
- **A list of errors** has at most 100 entries.
- **Lists** use cursor pagination, 50 items by default and 100 at most.
- **The list of responses** shows how many flags a response has, but no answer and no flag message, because a message repeats what the patient said. `form` finds all versions of a form, `flag` is `any` or `important`, and `from` (inclusive) and `before` (exclusive) are points in time.
- **Each read of a response** adds an audit entry, and so does each export. A client that shows a review uses the answer of the `POST` and does not read the response again.
- **Caching:** a definition's content is immutable, so its response is cacheable for a year. Everything else, with all answers, is never stored (`no-store`).
- **The medication search** always answers 200 for a text of 3 to 80 characters. When the external service does not answer in time, `available` is false and there are no results. A result is a FHIR coding, so the client can use it as an answer without a change.
- **A retry of a delivery** that does not need attention returns 409 (`delivery_not_failed`).
- **Browser reports** have fixed lists and narrow patterns for each field. A report that breaks one gets 400 as a whole. An instance accepts about 50 reports per second.
- **Rate limits** return 429 with `Retry-After`.
- **In the demo**, any request without a workspace returns 401 (`no_workspace`). A workspace that has reached a limit, such as 50 responses, returns 409 (`workspace_full`). A full server returns 503 (`demo_full`).

| Status | Meaning |
| --- | --- |
| 400 | The request is malformed |
| 401 / 403 | No valid session / role not allowed, or a change sent from another site |
| 404 | Missing, or belongs to another workspace |
| 409 | The state does not allow it, such as saving a submitted response |
| 412 / 428 | Old revision / revision required |
| 413 | The request is too large |
| 422 | The definition or answers break a rule |
| 503 | The API is not available |
