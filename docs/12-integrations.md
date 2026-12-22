# Integrations

The system calls two external services, chosen because they need opposite designs.

| | Medication search | Health record delivery |
| --- | --- | --- |
| When | While the patient types | After submission |
| Service | RxNorm API (US National Library of Medicine) | A simulated health record system that accepts FHIR R4 |
| Pattern | Synchronous, short timeout, fallback | Asynchronous, transactional outbox, retries |
| If it fails | The patient types the name as free text | The submission is safe and is delivered later |
| Patient sees | "The search is unavailable. Type the name instead." | Nothing; the submission is complete |

**The main rule: an external failure never blocks a save or a submission.** No external call runs inside a database transaction or a save request.

## Medication search

```mermaid
sequenceDiagram
  participant B as Browser
  participant A as API
  participant R as RxNorm
  B->>A: GET /api/lookups/medications?q=metformin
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
- Search starts at 3 characters, 300 ms after the last key. A new search replaces the old one. The call to the service still runs to its end, because a stopped call would look like a success to the circuit breaker.
- The adapter uses `approximateTerm`. It tolerates a spelling mistake, but it finds **whole words only**: "metformin" has results and "metf" has none. The page therefore asks for the whole name. The simulator behaves the same way.
- The service lists a code once for each vocabulary, sometimes without a name. The adapter takes one name for each code, if possible the one of RxNorm itself, and shows at most 10 results.
- The time budget is 1.5 seconds in total, with one retry only if at least 0.5 seconds remain.
- What the patient typed always counts as an answer, also when nobody adds it to the list. So a slow search never costs an answer.
- The question uses the FHIR type `open-choice`: the answer is a code (`valueCoding`) or free text (`valueString`). **The fallback is therefore a normal, valid answer.**
- The server checks the shape of a code but does not call RxNorm again on save. The clinician sees free text marked with "as typed, no code".

### Provider limits

The [RxNav terms](https://rxnav.nlm.nih.gov/TermOfService.html) allow at most 20 requests per second per IP address, may refuse service above that, and recommend caching for 12 to 24 hours. They were read again in phase 7. They ask for a fixed statement in the application, which is on the first page, and they do not allow the NLM name or logo to be used in any other way.

- Results are cached for 24 hours in memory and in a PostgreSQL table shared by all instances. A text without a result is only in memory, because it can be something private and not a medication.
- All instances together stay below 15 requests per second. Each instance gets a fixed share of that budget (`Integrations:MedicationSearchesPerSecond`, 7 by default); a search above it uses the fallback. A played failure uses nothing of it.
- After 429, or 403, which some services use for the same reason, the instance sends nothing until the time in `Retry-After` is over.
- Load tests always use the simulator, never the real service.

### Privacy

The search text leaves our system, so we send only that text: no patient, session, workspace, or response ID. The text is limited to 80 characters and is never logged. A note beside the field says that a public service gets it. The request has no trace header either, and the automatic tracing and logging of the HTTP client are off, because they record the address.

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
- Workers claim rows with `FOR UPDATE SKIP LOCKED` and a lease, then commit before the call. If a worker stops, the lease expires after one minute and another worker continues. Each attempt has its own lease ID, and a worker that lost its lease cannot write its result.
- The worker runs in the API process. It looks for due deliveries every 2 seconds and sends up to 8 at the same time.
- Delivery is **at least once**. Each request carries the response identifier in `If-None-Exist` (FHIR conditional create), so a repeated delivery does not create a duplicate. The same identifier is in the resource.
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
| 429 | Fallback; respect `Retry-After` | Retry; respect `Retry-After`, up to 4 hours |
| 3xx and other 4xx | Fallback and an error in the log (not for 403) | `needs-attention` immediately |
| Invalid response | Fallback and an error in the log | Retry, then `needs-attention` |

Delivery attempts wait about 10 s, 30 s, 2 min, 10 min, 30 min, 1 h, 2 h, and 4 h, plus up to 20% at random. After the ninth attempt, the delivery needs attention.

Each service has its own HTTP client, timeout, concurrency limit, and circuit breaker, so one slow service cannot use all resources. While a delivery circuit is open, attempts are postponed and not counted.

| | Medication search | Delivery |
| --- | --- | --- |
| Time limit of a call | What is left of 1.5 s | 10 s |
| Connections of one instance | 10 | 8 |
| Circuit opens | Half of at least 5 calls in 10 s fail | Half of at least 5 calls in 60 s fail |
| Circuit stays open | 15 s, then one test call | 30 s, then one test call |

A circuit counts timeouts, network errors, 408, and 5xx. A refusal such as 422 says that the service works. We set all values explicitly instead of accepting library defaults, because the two services need different ones.

## Code structure

Each service sits behind an interface that uses our own terms, such as `IMedicationSearch`. Provider formats stay inside the adapter. A question names a lookup source from a fixed server-side list, such as `medications`. **A definition can never contain a URL**, which prevents an admin from making the server call arbitrary addresses.

## Simulator and demo controls

A small simulator container implements both services. It has four modes: normal, slow, failing, and rejecting. Tests, load tests, and local development use it, so none of them needs the internet. Its medications have real names and invented codes. To try the real search locally:

```bash
MEDICATION_SEARCH_URL=https://rxnav.nlm.nih.gov/REST/ docker compose up --build --wait
```

While a mode other than normal is active, calls go to the simulator even then, because the real service cannot play a failure. The cache is not used, so the failure is visible at once. `Integrations:SimulatorUrl` switches the modes on; without it, they do not exist. A new mode for the health record system also makes its waiting deliveries due at once.

In the demo, an admin can open "Integrations" and choose a mode for their own workspace:

1. Set the health record system to **Fails**.
2. Submit a form as a patient. It succeeds normally.
3. See the delivery waiting, with its failed attempts.
4. Set it to **Works normally**.
5. Watch the delivery complete, with exactly one record at the destination.

Modes, circuits, and simulator data are separate for each workspace, so one visitor cannot affect another.
