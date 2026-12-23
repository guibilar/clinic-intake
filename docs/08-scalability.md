# Scalability

## Load model

Target: **500 patients filling forms at the same time**.

| Traffic | Assumption | Result |
| --- | --- | --- |
| Saves | One save per active patient every 10 seconds | 50 requests/s |
| Answer document | About 10 KB on average | 500 KB/s written, before database overhead |
| Definition reads | One per started form | Low, and cacheable |
| Submissions | 500 patients, about 10 minutes per form | About 1 request/s |

**Autosave is the main cost**, not form rendering. We test at 50 saves/s, then increase the load until a target fails, so we know the real limit and its cause.

## Design choices

- **Stateless API.** Sessions and data-protection keys live in PostgreSQL, so any instance can serve any request.
- **Immutable definitions.** Browsers and a CDN can cache a version by ID with no invalidation.
- **Memory cache per instance.** Instances cache definitions by version ID, up to a size limit. The small active-version lookup is always read from the database, so rollback takes effect immediately.
- **Fewer writes.** The client waits 2 seconds after the last change, sends at most one save at a time, and skips a save when nothing changed.
- **Short transactions.** No network call runs inside a database transaction.
- **Isolated external calls.** Each service has its own concurrency limit and circuit breaker. Deliveries run in the background and queue in PostgreSQL.
- **Fewer connections than PostgreSQL accepts.** Each instance opens at most 40 of the 100, so two instances fit. A request waits for a free connection instead of failing.
- **Bounded work.** Definitions, answers, pages, and request rates all have limits.
- **Retries with random delay,** so clients do not all return at the same moment after an outage.

The counters of the rate limits are in the memory of each instance. That is enough for one, and step 6 below changes it.

Workspace isolation takes priority over CDN sharing. Definitions are cached privately in the browser at first; shared CDN caching is limited to seeded, public forms.

## Growth path

Take a step only when measurements show its trigger.

| Step | Trigger | Change |
| --- | --- | --- |
| 1 | Start | One API instance, one PostgreSQL |
| 2 | API CPU above 70% at target load | More API instances behind the proxy |
| 3 | Connection pool is the limit | Tune the pool, then add PgBouncer |
| 4 | Clinician lists slow down saves | Read replica for lists |
| 5 | Response or audit tables slow down | Partition by month |
| 6 | Rate limits must be exact across instances | Add Redis for shared counters |
| 7 | Delivery work affects request latency | Run the delivery worker as a separate process from the same image |
| 8 | The PostgreSQL queue is the limit | Message broker, fed by the existing outbox |

Redis, a message broker, and microservices are not in the first design, because no current requirement needs them. The PostgreSQL outbox handles about one delivery per second at target load.

## Database

- Index responses by workspace, status, and submission time for the clinician list.
- Do not index answer content. No requirement searches inside answers, and the index would slow every save.
- Frequent updates to `answers` create dead rows. Watch table bloat in the load test and tune autovacuum if needed.
- Migrations must work with the previous application version, to allow rolling releases.

## Load tests

| Test | Purpose |
| --- | --- |
| Target load, 30 minutes | Check NFR-1 and NFR-2 |
| Increase until failure | Find the limit and its cause |
| 5 times the load for 1 minute | Check rate limits and recovery |
| Stop one of two instances | Check NFR-3 |
| Both external services down, at target load | Check NFR-13 |
| Health record down for 30 minutes, then normal | Check that the backlog clears without a new overload |
| Definition cache on and off | Measure what the cache really gives |

The [results](15-load-tests.md) have the hardware, data size, commit, and test script, and also the targets that were missed.
