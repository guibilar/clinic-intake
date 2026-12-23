# Runbooks

One section for each alert in [Observability](06-observability.md). The rules are in [`deploy/grafana/alerts.yaml`](../deploy/grafana/alerts.yaml), and Grafana links each alert to its section here. The local system sends no messages; a real one adds a contact point.

**First, always:** open the dashboard *Clinic Intake: service* on `http://localhost:3000`. Look for the moment when the graph changed, and compare it with the last release, the last publication in the audit log, and the other panels.

To follow one error: take the trace ID from the user, the log, or an example in the graph, and search for it in Grafana under *Explore*, in Tempo for the trace and in Loki for the logs.

```logql
{service_name="clinic-intake-api"} | trace_id = "0af7651916cd43dd8448eb211c80319c"
```

## Saves are failing

**Meaning:** more than 1% of the saves end with 5xx for 5 minutes. Refused saves (4xx) do not count.

**For patients:** the page keeps the answers, says so, and tries again. They lose answers only if they close the page.

1. Look for the entry `request.failed` in the logs, and at its exception type.
2. Is every request failing, not only the saves? Then see [Database pool](#database-pool), and check that PostgreSQL runs and has free disk space.
3. Did it start with a release? Deploy the previous version. Migrations work with it.
4. Afterwards, *Saves per second* shows a short peak: the pages send what they kept.

## API errors

**Meaning:** more than 2% of all requests end with 5xx for 5 minutes.

1. *Slowest routes* and the logs show whether one route fails or all of them.
2. One route: find the exception by trace ID. A release or a new form version is the likely cause. For a form version, an admin makes the previous version active again.
3. All routes: the cause is shared. Check PostgreSQL first, then the API process (CPU and memory).

## API is silent

**Meaning:** no API instance sent a metric for about three minutes. The other alerts work with these metrics, so they stay quiet when the whole API is down.

1. Open the application. If it works, only the telemetry is broken: check `OTEL_EXPORTER_OTLP_ENDPOINT` and the collector.
2. If it does not work, read the last lines of the API: `docker compose logs --tail 50 api`. An instance that cannot start says why there.
3. After a failed migration, the API does not start. See `docker compose logs migrate`.

## Slow saves

**Meaning:** p95 of the saves is above 500 ms for 10 minutes. The objective is 200 ms.

1. Compare *Duration of a save* with *Duration of a database command*. If both rose, the database is slow. If only the save rose, requests wait inside the API.
2. *Database pool in use* near 100%: see [Database pool](#database-pool).
3. *CPU of the API* near the number of cores: start another instance, for example `docker compose up -d --scale api=2`. [Load tests](15-load-tests.md) shows how much one instance can do.
4. A slow database: look for long statements and for locks.

```sql
SELECT pid, state, wait_event_type, now() - xact_start AS age, left(query, 80)
FROM pg_stat_activity WHERE datname = 'clinic' AND state <> 'idle' ORDER BY age DESC;
```

## Database pool

**Meaning:** an API instance uses more than 80% of its 40 connections for 5 minutes. When none is free, requests wait, and after 15 seconds they fail.

1. Run the statement of [Slow saves](#slow-saves). One old transaction with many others behind it is a lock: end it with `SELECT pg_terminate_backend(pid)`.
2. If all statements are short, there is more traffic than the instance can serve. Start another instance. PostgreSQL accepts 100 connections, which is enough for two instances.
3. For more than two instances, add PgBouncer first. See the growth path in [Scalability](08-scalability.md).

## Unknown component type

**Meaning:** at least one browser got a question type that it cannot show. The patient sees the text of the question with a request to tell the clinic the answer. If the question is required, they cannot submit.

1. The log entries `client.error` have the type and the version of the client.
2. The version is old: the patient has a page from before the last release. A new load of the page solves it, and nothing else is necessary.
3. The version is current: a form uses a type that no client knows. An admin makes the previous version of the form active again. Then find out why the publication check accepted the type.

Everybody can call the report endpoint. A report with a type that no definition contains is an invention.

## Deliveries are late

**Meaning:** the oldest waiting delivery is more than 15 minutes old. Patients see nothing of this, and no form is lost.

1. *Open circuit breakers* and *Attempts per minute* show whether the health record answers.
2. The health record is down: tell its operator. The deliveries continue without any action when it works again.
3. The health record works, but there are no attempts: the worker has a problem. Look for `delivery.worker_failed` in the logs.
4. Attempts succeed, but the number of waiting deliveries grows: the health record is too slow for the traffic.

## Delivery needs attention

**Meaning:** the health record refused a form, or did not take it within the time limit for automatic attempts. No automatic attempt follows.

1. The page *Integrations* in the admin area lists the delivery with its last result. The log entry `delivery.needs_attention` has the same code.
2. A refusal means that the two systems disagree about the content or the address. Compare the export of the response with [FHIR conformance](13-fhir-conformance.md), and correct the cause.
3. Then press *Try again* beside the delivery. The health record recognizes a form that it already has, so another attempt creates no second record.

## Search is degraded

**Meaning:** more than 20% of the medication searches got nothing from the service for 10 minutes. Failures that an admin plays do not count.

**For patients:** they type the name of the medication, and it is a valid answer.

1. *Duration of an external call* shows whether the service is slow or gone. A call has a short time limit.
2. The service is down: nothing to do. Common names still come from the cache.
3. The entry `lookup.unexpected_reply` in the logs means that the service changed its format. The adapter needs a change, and the weekly check in CI shows the difference.
4. Refusals with status 429 mean too much traffic from our address. The limit is in [Integrations](12-integrations.md).

## Demo cleanup

Expired workspaces stay in the database, although visitors were told that they are deleted after 24 hours.

1. *Time since the last cleanup* on the dashboard *Clinic Intake: integrations* shows since when. No line means that it never worked.
2. Is the container there? `docker compose ps -a cleanup`, and then `docker compose logs cleanup`.
3. An error about the password or a permission: the role `clinic_cleanup` is wrong or missing. The script `deploy/postgres/01-roles.sh` creates it only in a new database.
4. After the repair, one run deletes everything that is late. The panel *Workspaces in an hour* shows it.

## Each alert was triggered once

On 22 and 23 December 2026, with the load test on and the real waiting times. Each fault was real, and not one that an admin played, because those never alert.

| Alert | What was done | Fired after |
| --- | --- | --- |
| API errors | PostgreSQL stopped for 8 minutes | 6 minutes |
| Saves are failing | The table of the responses locked for 12 minutes | 6 minutes |
| Database pool | The same lock: all 40 connections waited for it | 5 minutes |
| Slow saves | The same lock | 11 minutes |
| API is silent | The API stopped for 4 minutes | 4 minutes |
| Unknown component type | A browser got a form with the type `attachment` | 30 seconds |
| Deliveries are late | The health record stopped for 30 minutes | 16 minutes |
| Search is degraded | The medication search stopped for 30 minutes | 12 minutes |
| Delivery needs attention | A wrong address for the health record | 40 seconds |
| Demo cleanup | The system ran without the container `cleanup` | 10 minutes |

The rule *API is silent* was tried again after the cleanup got its own process. At first both had the same service name, and the alert stayed quiet while the cleanup ran. Now the cleanup is `clinic-intake-cleanup`.

For *Demo cleanup*, the rule had no value at all. The other case, a cleanup that worked before and stopped 2 hours ago, was not waited for.

All of them ended by themselves after the repair, except one: a delivery that needs attention waits for a person.
