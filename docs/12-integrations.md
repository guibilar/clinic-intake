# Integrations

The system calls two external services, chosen because they need opposite designs.

| | Medication search | Health record delivery |
| --- | --- | --- |
| When | While the patient types | After submission |
| Service | RxNorm API (US National Library of Medicine) | A simulated health record system that accepts FHIR R4 |
| Pattern | Synchronous, short timeout, fallback | Asynchronous, transactional outbox, retries |
| If it fails | The patient types the name as free text | The submission is safe and is delivered later |
| Patient sees | "Search is unavailable. Type the name instead." | Nothing; the submission is complete |

**The main rule: an external failure never blocks a save or a submission.** No external call runs inside a database transaction or a save request.

## Medication search

```mermaid
sequenceDiagram
  participant B as Browser
  participant A as API
  participant R as RxNorm
  B->>A: GET /api/lookups/medications?q=ator
  alt In cache
    A-->>B: Results
  else Service responds
    A->>R: Search (short timeout)
    R-->>A: Matches
    A-->>B: Results, then cached
  else Timeout, error, or open circuit
    A-->>B: 200, available: false
    B->>B: Offer free text
  end
```

- The browser calls only our API, never RxNorm.
- Search starts at 3 characters, 300 ms after the last key. A new search cancels the old one.
- The time budget is 1.5 seconds in total, with one retry only if time remains.
- The question uses the FHIR type `open-choice`: the answer is a code (`valueCoding`) or free text (`valueString`). **The fallback is therefore a normal, valid answer.**
- The server checks the shape of a code but does not call RxNorm again on save. The clinician sees free-text answers marked as "not coded".

### Provider limits

The [RxNav terms](https://rxnav.nlm.nih.gov/TermOfService.html) allow at most 20 requests per second per IP address, answer 429 above that, and recommend caching for 12 to 24 hours. They do not allow the NLM name or logo to be used with the application. Read the current terms again before phase 7.

- Results are cached for 24 hours in memory and in a PostgreSQL table shared by all instances.
- All instances together stay below 15 requests per second. Each instance gets a fixed share of that budget; a search above it uses the fallback.
- Load tests always use the simulator, never the real service.

### Privacy

The search text leaves our system, so we send only that text: no patient, session, workspace, or response ID. The text is limited to 80 characters and is never logged. A note beside the field says that the search uses an external service.

## Health record delivery

```mermaid
sequenceDiagram
  participant P as Patient
  participant A as API
  participant D as PostgreSQL
  participant W as Delivery worker
  participant H as Health record (simulated)
  P->>A: Submit
  A->>D: One transaction: response, flags, audit, delivery
  A-->>P: Submitted
  W->>D: Claim a due delivery with a lease
  W->>H: Send FHIR QuestionnaireResponse
  alt Accepted
    W->>D: Mark as delivered
  else Temporary failure
    W->>D: Set the next attempt
  else Permanent failure or attempts used up
    W->>D: Mark as needs attention
  end
```

- The delivery row is written in the submission transaction, so a submission cannot exist without its delivery.
- Workers claim rows with `FOR UPDATE SKIP LOCKED` and a lease, then commit before the call. If a worker stops, the lease expires and another worker continues.
- Delivery is **at least once**. Each request carries the response identifier in `If-None-Exist` (FHIR conditional create), so a repeated delivery does not create a duplicate.
- The payload is built from the locked response and its pinned form version, so every attempt sends the same content.

| Status | Meaning |
| --- | --- |
| `pending` | Waiting for the first or next attempt |
| `sending` | Claimed by a worker |
| `delivered` | Accepted; the external ID is stored |
| `needs-attention` | An admin must act; "Retry" sets it back to `pending` |

## Failure policy

| Result | Medication search | Delivery |
| --- | --- | --- |
| Timeout, network error, 408, 5xx | Fallback | Retry |
| 429 | Fallback; respect `Retry-After` | Retry; respect `Retry-After` |
| Other 4xx | Fallback and alert | `needs-attention` immediately |
| Invalid response | Fallback and alert | Retry, then `needs-attention` |

Delivery attempts wait about 10 s, 30 s, 2 min, 10 min, 30 min, 1 h, 2 h, and 4 h, with random variation. After that, the delivery needs attention.

Each service has its own HTTP client, timeout, concurrency limit, and circuit breaker, so one slow service cannot use all resources. While a delivery circuit is open, attempts are postponed and not counted. We set all values explicitly instead of accepting library defaults, because the two services need different ones.

## Code structure

Each service sits behind an interface that uses our own terms, such as `IMedicationSearch`. Provider formats stay inside the adapter. A question names a lookup source from a fixed server-side list, such as `medications`. **A definition can never contain a URL**, which prevents an admin from making the server call arbitrary addresses.

## Simulator and demo controls

A small simulator container implements both services. It has four modes: normal, slow, failing, and rejecting. Tests, load tests, and local development use it, so none of them needs the internet.

In the demo, an admin can open "Integrations" and choose a mode for their own workspace:

1. Set the health record to **failing**.
2. Submit a form as a patient. It succeeds normally.
3. See the delivery waiting, with its failed attempts.
4. Set the service to **normal**.
5. Watch the delivery complete, with exactly one record at the destination.

Modes, circuits, and simulator data are separate for each workspace, so one visitor cannot affect another.
