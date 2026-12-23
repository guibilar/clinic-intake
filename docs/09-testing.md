# Testing

## Shared fixtures

`contracts/fixtures/` is the core of the test strategy. Each case holds a definition, answers, and the expected enabled items, errors, and flags. The C# and TypeScript engines run every evaluation case, and CI fails if either differs. Definition rules and flags run only on the server, so only the C# engine runs those cases. A coverage test fails when an error code, question type, or operator has no fixture. Every rule bug gets a fixture before its fix.

## Test layers

| Layer | Covers | Tools |
| --- | --- | --- |
| Engine | Rules, validation, limits | xUnit, Vitest, shared fixtures |
| Property | Random valid forms give the same result in both engines | `fixtures/generated.json`: TypeScript results from a recorded seed, checked by C# |
| API integration | Endpoints, transactions, permissions | xUnit, Testcontainers with real PostgreSQL |
| Integration adapters | Each failure mode, timeout, and circuit state | xUnit with the simulator |
| Contract | OpenAPI and generated types are current | CI comparison |
| Component | Each question type and the fallback | Angular and React test tools |
| End to end | The demo story as the guide tells it, with publishing and rollback; the guide in Chromium and WebKit; patient pages also in Firefox | Playwright |
| Accessibility | Patient pages | axe, keyboard and layout tests, plus a [checklist](16-accessibility.md) |
| Architecture | Module boundaries | Automated dependency test |
| Load | Scalability targets | k6 |

## Tests that must exist

- A person can add a conditional question and publish it without JSON.
- The studio shows a draft completely, or says that it cannot, also for a randomly damaged one.
- A response on version 1 can be completed after version 2 is published.
- A rollback affects new responses only.
- Every endpoint rejects data from another workspace.
- An answer to a disabled question is rejected.
- Two saves with the same revision: one succeeds and one gets 412.
- Two concurrent submissions create one submission and one set of flags.
- If a bulk publish contains one invalid form, no form is published.
- With both external services down, a patient can complete and submit a form.
- If the worker stops after sending but before recording success, the destination still has one record.
- A rolled-back submission leaves no delivery.
- The marker value, also used as a medication search, never appears in logs, traces, metrics, or audit entries.
- An old response shows and exports the question text of its own version.
- Each audited action creates exactly one entry, also with concurrent requests. When the entry fails, the action does not happen and no answer is sent.
- An independent R4 validator accepts the export of every accepted submission in the fixtures.
- Both renderers show the same questions for each seeded form.
- A visitor can finish every step of the guide, and two visitors do not see each other.
- The cleanup deletes everything of an expired workspace and nothing else. The database refuses other deletions.

## CI

Every pull request runs formatting, static analysis, builds, tests, security scans, bundle-size checks, and documentation link checks. A small check calls the real RxNorm API each week to detect format changes; it never blocks a pull request. To run it: `LIVE_LOOKUP=1 dotnet test`. [Load tests](15-load-tests.md) run manually, because shared CI machines give unreliable timings.
