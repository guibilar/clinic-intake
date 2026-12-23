# Observability

We use four separate signals. Logs explain an event, metrics show a trend, traces show where time went, and the audit log shows who did what.

## The main rule

**Telemetry never contains answers, patient names, question option values chosen by a patient, tokens, cookies, or request and response bodies.** Record IDs, versions, counts, durations, and error codes instead.

We log an allow-list of fields, because a deny-list misses new ones. A test submits a unique marker value and fails if it appears in any telemetry.

Two consequences for developers: a log entry holds the message **template**, not the text with its values, and an exception is logged as its type and stack trace, without its message. To log a new value, add its name to `LogFields`, and only if it can never hold patient input.

## Logs

- Structured JSON to standard output, collected by the platform.
- UTC timestamps and stable event names.
- Every entry has `service`, `version`, `environment`, `traceId`, and `event`. Entries also have `workspaceId`, `formId`, `formVersion`, `sectionId`, `sectionVersion`, `responseId`, and `staffId` when relevant.

| Level | Use | Example |
| --- | --- | --- |
| Error | A request or job failed unexpectedly, or a person must act | `response.save_failed`, `delivery.needs_attention` |
| Warning | Unusual, but handled | `delivery.attempt_failed` |
| Information | A business event | `staff.signed_in`, `form.published`, `response.submitted`, `response.reviewed`, `delivery.delivered` |
| Debug | Local diagnosis, off in production | `rules.evaluated` |

Expected validation failures are metrics, not errors. Autosaves are metrics and sampled traces, not Information logs, because their volume hides useful events.

## Traces

- W3C trace context flows from the API to the database. Each trace starts at the API: the proxy removes trace headers from outside, so that a client cannot choose an ID or switch off the trace of its own error. A browser error report carries the trace ID of the failed response.
- Custom spans cover definition loading, rule evaluation, publishing, and submission.
- SQL parameters are not recorded.
- A call to an external service has its own span with the service and the outcome. The address is not recorded, because it contains the search text. The automatic HTTP client instrumentation and its logs are off, and the proxy logs the path only.
- A delivery stores the trace ID of its submission. Each attempt is a new trace, `delivery.send`, with a link to the submission.
- The collector keeps all error and slow traces, and 10% of the rest.

## Metrics

| Metric | Labels |
| --- | --- |
| Request count and duration | route, method, status class |
| `intake.responses.started`, `intake.responses.submitted` | form |
| `intake.save.duration` | none |
| `intake.save.failures` | reason, the code of the problem |
| `intake.save.conflicts` | none |
| `intake.validation.failures` | rule code |
| `forms.published`, `forms.rolled_back` | none |
| `staff.sign_in.failures` | reason |
| `rules.evaluation.duration` | operation |
| `definitions.cache.requests` | hit or miss |
| `integration.requests`, `integration.duration` | service, outcome, simulated |
| `integration.circuit.state` | service |
| `lookup.requests` | simulated |
| `lookup.fallbacks` | reason, simulated |
| `delivery.attempts` | outcome, simulated |
| `delivery.pending`, `delivery.needs_attention`, `delivery.oldest_age` | none. Each instance reads the same table, so use the maximum and not the sum. |
| `demo.workspaces.created`, `demo.workspaces.refused` | none; reason |
| `cleanup.workspaces.deleted`, `cleanup.last_success` | none. The second one is a point in time |
| Database pool use and command duration | operation |
| `client.errors` | code, route template |
| `client.vitals.lcp`, `client.vitals.inp`, `client.vitals.cls` | route template |

`simulated` is true while an admin plays a failure. The backlog metrics leave out a workspace that plays one.

IDs are never metric labels, because each value creates a new time series.

## Browser

The main client reports uncaught errors, failed saves, unknown types, and Core Web Vitals to `POST /api/client-errors`. The payload has fixed fields only: error code, component type, app version, route template, and trace ID. Free-text error messages are not sent, because they can contain answers.

- Nobody has to sign in to send a report, so the API trusts nothing in it. Each field has a fixed list or a narrow pattern, and an unknown route becomes `other`, so a caller cannot create a new time series.
- The app version is the hash in the name of the main script, which the build creates from the content.
- One page sends at most 20 errors, and an unknown type once. Without a connection, or while the API cannot take them, the errors wait.
- An unknown type in the studio is not reported. No patient has a draft, and it must not start the alert.
- One visit counts once in each Core Web Vital, with the value at the first time that the page is hidden. A later layout shift is not in it.
- The React demo client sends no reports.

## Service objectives

| Objective | Target over 30 days |
| --- | --- |
| Successful API requests | 99.5% |
| Successful saves (excluding 4xx) | 99.9% |
| Saves faster than 200 ms on the server | 95% |

## Dashboards

Grafana on <http://localhost:3000> has two, from files in `deploy/grafana/dashboards/`:

- **Service:** the three objectives, saves, failed requests, slow routes, the database pool, and the CPU. It is the first page.
- **Integrations and browsers:** searches, deliveries, circuit breakers, browser errors, and page speed.

A dashed red line in a graph is the limit of its alert.

## Alerts

| Alert | Condition |
| --- | --- |
| Saves are failing | More than 1% fail for 5 minutes |
| API errors | More than 2% are 5xx for 5 minutes |
| API is silent | No instance sends metrics for about 3 minutes |
| Slow saves | p95 above 500 ms for 10 minutes |
| Database pool | Above 80% used for 5 minutes |
| Unknown component type | Any occurrence in production |
| Deliveries are late | The oldest pending delivery is more than 15 minutes old |
| Delivery needs attention | Any occurrence |
| Search is degraded | More than 20% fallbacks for 10 minutes |
| Demo cleanup | No successful run for 2 hours, or no value at all |

The rules are in [`deploy/grafana/alerts.yaml`](../deploy/grafana/alerts.yaml), and each one links to its [runbook](14-runbooks.md). No message goes out from the local system; a real one adds a contact point. Ratio alerts need a minimum number of requests, so one failure at night does not page anyone. Failures that a visitor causes with the simulator are labelled and never alert.

## Audit log

The audit log is product data in PostgreSQL, not a log stream. An entry holds actor, action, target, time, and trace ID, and never an answer. It is written in the same transaction as the change. For a staff read, the entry is committed before the response is sent. The application's database role can insert and read entries, but cannot update or delete them. Only the cleanup, with its own role, deletes them together with their workspace.

| Action | When |
| --- | --- |
| `response.submitted` | A patient submits. The entry has no staff member. |
| `response.read`, `response.exported` | A clinician opens or exports one response. A list has no answers, so it adds no entry. |
| `response.reviewed` | The first review of a response |
| `form.published`, `section.published` | One entry for each new version, also for each form of a bulk publish |
| `form.rolled_back`, `form.activated` | An admin activates an older or a newer version |
| `delivery.retried` | An admin starts a delivery again |

A refused request, or one that changes nothing, adds no entry. An entry also holds the name of the staff member at that time, and the short name and version of the form or section.

## Retention

| Data | Kept for |
| --- | --- |
| Logs | 14 days |
| Traces | 7 days |
| Metrics | 30 days |
| Audit entries | The life of the workspace |

The [server](17-deployment.md) sets these times. The local system keeps everything until `docker compose down`.
