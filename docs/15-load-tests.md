# Load tests

The script is [`load/patients.js`](../load/patients.js), for [k6](https://k6.io). The plan and the load model are in [Scalability](08-scalability.md).

**In short:** at the target load, one small instance answers a save in 8.5 ms (p95), and the target is 200 ms. It carries about 680 saves per second on this machine, 13 times the target. Then the four processor cores are the limit.

## How it was measured

| | |
| --- | --- |
| Date | 22 December 2026 |
| Machine | One virtual machine with 4 cores (Intel Xeon, 2.1 GHz) and 16 GB of memory |
| System | `docker compose up --build --wait` of phase 8: one API instance with 40 connections, PostgreSQL 18, nginx, and the telemetry |
| Load | k6 1.5.0 **on the same machine**, so it takes a part of the processor |
| Patients | 500 with an open form. Each has a session, saves about every 10 seconds, and submits after 60 saves |
| A save | A valid document of 10 KB, the size in the load model |
| Data | An empty database at the start. The first run left 2,400 responses, and all runs together left more than 10,000 |
| Commit | `3bd3bca` for the first two rows, `e890612` for all others |

The times are what k6 measured, from the first byte of the request to the last byte of the answer, through the proxy.

## Results

| Test | Saves per second | Save p95 | Definition p95 | Failed requests | Target |
| --- | --- | --- | --- | --- | --- |
| Target load, 30 minutes | 50 | 8.5 ms | 1.7 ms | 0 of 99,444 | Met |
| Increase until failure, **first try** | up to about 420 | 2,289 ms | 2,762 ms | 27% | [Failed](#the-first-limit-was-the-proxy) |
| Increase until failure | up to about 700 | 900 ms | 34 ms | 0 of 161,317 | The limit is below |
| 5 times the load for 1 minute | 250 | 8.3 ms | 1.7 ms | 0 of 24,610 | Met |
| One of two instances stops, then is killed | 50 | 7.8 ms | 1.9 ms | 0 of 9,595 | Met |
| Both external services down, 30 minutes | 50 | 7.3 ms | 1.5 ms | 0 of 99,273 | Met |
| The 10 minutes after that outage | 50 | 5.7 ms | 1.0 ms | 0 of 34,044 | Met |

The targets are NFR-1 (p95 below 200 ms for a save and 100 ms for a definition), NFR-2 (errors below 0.1%), NFR-3, and NFR-13.

## The limit

The load rose every 40 seconds:

| Saves per second | Save p95 on the server | Database command p95 | Processor of the API |
| --- | --- | --- | --- |
| 100 | 5 ms | 5 ms | 0.4 cores |
| 290 | 9 ms | 5 ms | 0.8 cores |
| 480 | 22 ms | 9 ms | 1.0 cores |
| 600 | 50 ms | 36 ms | 1.0 cores |
| 680 | 50 ms | 40 ms | 1.1 cores |
| 700 | 888 ms | 48 ms | 1.1 cores |

**The cause is the processor of the machine.** At 700 saves per second, the API (1.1 cores), PostgreSQL (1.0), k6 (0.9), and the telemetry (0.8) use all four cores together. More work then waits, connections stay in use longer, and the pool of 40 fills. No request fails, but p95 passes the target.

So this number belongs to this machine. The next step on real servers is to give PostgreSQL its own machine, and only then to add API instances.

### The first limit was the proxy

The first try failed at about 470 requests per second, while the API and the database still had room. Two settings of nginx were the cause, and its log named both:

- It opened a new connection to the API for each request. A closed connection keeps its port for 60 seconds, and 28,232 ports for 60 seconds are 470 per second. 41,669 requests found no free port and got a 503.
- A worker process could have 1,024 connections, and each request needs two. 458 requests got a 500.

Now nginx keeps its connections to the API open and allows more of them.

## An instance stops

Two instances ran at the target load. One stopped normally, came back, and was then killed without a warning. No request failed, and no accepted save was lost: each save names the revision of the one before it, so a lost one would have shown as a conflict, and there was none.

The first requests to the dead address wait for a connection, and nginx then uses the other instance. This wait was up to 3 seconds in the first try. Now it is at most one, and the slowest save took 629 ms.

## Without the external services

The simulator of both services was stopped for 30 minutes at the target load. The saves did not become slower. A search without the service answered in 5 ms, because the circuit breaker does not wait for a service that is down.

1,454 submitted forms waited at the end of the outage. They were all delivered within two minutes, with the normal load still on, and none was delivered twice. While the circuit is open, a delivery is postponed and not counted as an attempt, so the long waits between attempts did not apply.

## The definition cache

300 saves per second for 70 seconds, with 500 patients who start within the first seconds:

| | Cache on | Cache off |
| --- | --- | --- |
| Save, median | 4.5 ms | 8.8 ms |
| Save, p95 | 11 ms | 1,510 ms |
| Definition read, median | 14 ms | 460 ms |
| Processor of the API | 0.75 cores | 1.13 cores |

Each save needs the definition to check the answers. Without the cache, the API reads and parses it each time, and it cannot keep up while many patients start together. The setting is `CACHED_VERSIONS=0 DEMO_WORKSPACES=false docker compose up -d --wait`.

## What these tests do not show

- k6 repeats the same characters to fill a document, and PostgreSQL compresses them well. Real answers need more disk space and more disk writes.
- Everything ran on one machine, without a real network between the parts.
- No clinician used the lists at the same time.
- 30 minutes are too short to show slow growth of the tables or of the memory. In this time, the memory of the API did not grow, and PostgreSQL cleaned the table of the responses 31 times.
- The tests run without the rate limits of the public demo, so the spike was served and not refused.

## Run it

```bash
DEMO_WORKSPACES=false docker compose up --build --wait
load/run.sh target                # 30 minutes; DURATION=1m for a short one
load/run.sh limit
load/run.sh spike
```

For two instances: `DEMO_WORKSPACES=false docker compose up -d --scale api=2`. For an outage: `docker compose stop simulator`. The graphs are on the dashboard of Grafana, on <http://localhost:3000>. The runs write into the database of the demo, and `docker compose down --volumes` removes it.
