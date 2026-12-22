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
| Database pool use and command duration | operation |

`simulated` is true while an admin plays a failure. The backlog metrics leave out a workspace that plays one.

IDs are never metric labels, because each value creates a new time series.

## Browser

From phase 8, the client reports uncaught errors, failed saves, unknown types, and Core Web Vitals. The payload has fixed fields only: error code, component type, app version, route template, and trace ID. Free-text error messages are not sent, because they can contain answers.

## Service objectives

| Objective | Target over 30 days |
| --- | --- |
| Successful API requests | 99.5% |
| Successful saves (excluding 4xx) | 99.9% |
| Saves faster than 200 ms on the server | 95% |

## Alerts

| Alert | Condition |
| --- | --- |
| Saves are failing | More than 1% fail for 5 minutes |
| API errors | More than 2% are 5xx for 5 minutes |
| Slow saves | p95 above 500 ms for 10 minutes |
| Database pool | Above 80% used for 5 minutes |
| Unknown component type | Any occurrence in production |
| Deliveries are late | The oldest pending delivery is more than 15 minutes old |
| Delivery needs attention | Any occurrence |
| Search is degraded | More than 20% fallbacks for 10 minutes |
| Demo cleanup | No successful run for 2 hours |

The alert rules and the dashboards arrive in phase 8. The metrics for them exist now. Each alert links to a short runbook. Ratio alerts need a minimum number of requests, so one failure at night does not page anyone. Failures that a visitor causes with the simulator are labelled and never alert.

## Audit log

The audit log is product data in PostgreSQL, not a log stream. An entry holds actor, action, target, time, and trace ID, and never an answer. It is written in the same transaction as the change. For a staff read, the entry is committed before the response is sent. The application's database role can insert and read entries, but cannot update or delete them. From phase 9, a separate cleanup role removes expired demo workspaces.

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
