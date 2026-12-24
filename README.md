# Clinic Intake

A patient intake application whose forms are defined by the backend. Clinic staff change a form, publish it, and patients see the new version without a frontend release.

> **Status: all nine phases are built.** The demo runs on your machine with one command, or on a [server of your own](docs/17-deployment.md). A public address comes next. See the [roadmap](docs/10-roadmap.md).
>
> **Demo software.** Use invented patients only. This is not a medical device, gives no medical advice, and makes no compliance claim.

<img src="docs/images/demo.gif" width="880" alt="A recording of 16 seconds: a patient answers that they smoke, and more questions appear. An admin adds the question Do you sleep well and publishes the form. A new patient gets that question in the React client.">

## What it demonstrates

- **Server-driven UI:** the API sends a form definition; the client renders it from a fixed set of components.
- **Safe change:** published versions never change, open forms keep their version, and a rollback takes one action.
- **One set of rules, two runtimes:** the C# and TypeScript rule engines pass the same test fixtures.
- **Failure isolation:** the intake keeps working when an external service is slow or down.
- **A real standard:** definitions and answers use a documented subset of HL7 FHIR R4.

## The demo

| The start | The guide |
| --- | --- |
| <img src="docs/images/demo-start.png" width="320" alt="The first page on a phone: what the demo is, a button to start it, and that everything is deleted after 24 hours"> | <img src="docs/images/demo-guide.png" width="320" alt="The first form page on a phone: at the top the choice between patient, admin, and clinician, and an open guide with step 1 of 7"> |

Each visitor gets a clinic of their own for 24 hours, with forms and answers in it. One click changes between the patient, the admin, and the clinician. A guide leads through the story in 7 steps:

1. Two forms look different, but the page has no code for either.
2. An answer makes new questions appear.
3. An admin adds a question and publishes it.
4. A form that is already open keeps its questions, and a new one has the change.
5. A clinician reads the answers with their flags.
6. The admin goes back to the earlier version.
7. The health record system fails, and the patient does not notice.

## The patient form

| A step | The review |
| --- | --- |
| <img src="docs/images/intake-step.png" width="320" alt="The Symptoms step on a phone, with a follow-up question that appeared after the answer Chest pain"> | <img src="docs/images/intake-review.png" width="320" alt="The review page on a phone, with all answers and the questions that still need one"> |

Everything between the progress bar and the buttons comes from a [JSON definition](contracts/forms/cardiology/5.json).

## The studio

<img src="docs/images/studio.png" width="720" alt="The studio on a wide screen: on the left the questions of the cardiology form with one open question and its condition, on the right a live preview">

An admin edits questions, conditions, and limits beside a live preview. The preview uses the same renderer and rules as the patient form.

| Changes before a publication | A problem beside its question |
| --- | --- |
| <img src="docs/images/studio-changes.png" width="320" alt="The changes since the active version, in words: one question added, with its condition, and one changed text"> | <img src="docs/images/studio-problem.png" width="320" alt="A question with the problem: A condition is not complete"> |

## Publishing

| A form | A shared section |
| --- | --- |
| <img src="docs/images/admin-publish.png" width="320" alt="The editor after a publication: version 3 is active, and versions 1 and 2 can become active again"> | <img src="docs/images/admin-section.png" width="320" alt="A new version of the section Medications, with the two forms that still use version 1 and a button that updates both"> |

New patients get a published version at once. Patients with an open form keep the version that they started.

## The clinician

| Submitted forms | One response | The audit log |
| --- | --- | --- |
| <img src="docs/images/clinic-list.png" width="240" alt="The list of submitted forms on a phone, with filters, the number of flags, and who reviewed each form"> | <img src="docs/images/clinic-summary.png" width="240" alt="One response: the answers with a flag come first, the important one at the top"> | <img src="docs/images/admin-audit.png" width="240" alt="The audit log, which shows who read, reviewed, or submitted which response"> |

A response always shows the questions that the patient saw, also after the form changed. The export is a FHIR R4 resource, and an independent validator checks it on each test run.

## External services

| Medication search | An outage, shown on purpose |
| --- | --- |
| <img src="docs/images/medication-search.png" width="320" alt="A question on a phone with one chosen medication, a search text, and the results of the search"> | <img src="docs/images/integrations.png" width="320" alt="The integrations page: the health record system is set to fail, and a submitted form waits after its first attempt"> |

The two services need opposite designs. A search must answer while the patient types, so it has a short limit and a fallback: the typed name is a valid answer. A delivery can wait, so it goes through an outbox in PostgreSQL and is sent again until it arrives, once. An admin can make each service slow, failing, or rejecting. The patient can always finish. See [Integrations](docs/12-integrations.md).

This product uses publicly available data from the U.S. National Library of Medicine (NLM), National Institutes of Health, Department of Health and Human Services; NLM is not responsible for the product and does not endorse or recommend this or any other product.

## A second client

<img src="docs/images/react-client.png" width="320" alt="The cardiology form in the React client on a phone: the same questions as in the main client, on one page">

The main client uses Angular. A small [React client](web/apps/react-demo/src) gets the same definitions and draws the same questions. A test compares both on every demo form.

## Under load

<img src="docs/images/dashboard-service.png" width="720" alt="The service dashboard in Grafana during a test: PostgreSQL stops, and later a lock blocks all saves. The marks show when the alerts fired">

This is the dashboard while a test stops the database and then blocks it. Without a fault, one API instance on a machine with four cores serves the target load of 50 saves per second with a p95 of 8.5 ms, and reaches its limit at about 680. The first load test failed much earlier and found a wrong setting in the proxy. See [Load tests](docs/15-load-tests.md) and [Runbooks](docs/14-runbooks.md).

## Run it

You need Docker with Compose. From the repository root:

```bash
docker compose up --build --wait
```

| Address | What it is |
| --- | --- |
| <http://localhost:8080> | The application |
| <http://localhost:8080/react/> | The same forms in a second client |
| <http://localhost:8080/as/admin> | The studio. `/as/clinician` opens the submitted forms |
| <http://localhost:8080/admin/integrations> | Makes an external service fail, and shows each delivery |
| <http://localhost:8080/diagnostics> | Causes an error on purpose and shows its ID |
| <http://localhost:3000> | Grafana, with dashboards, alerts, logs, traces, and metrics |

To follow an error ID in Grafana, open **Explore**, choose **Tempo**, and enter the ID. For its logs, choose **Loki** and run `{service_name="clinic-intake-api"} | trace_id="<ID>"`.

`docker compose down` stops the system. Add `--volumes` to delete the database too. A database from before phase 9 needs that once, because it has no role for the cleanup.

With `DEMO_WORKSPACES=false docker compose up --build --wait`, all visitors share one clinic without limits, and staff sign in at `/admin` as `admin@example.org` or `clinician@example.org`, with the password `local-staff`.

## Develop

You need the .NET 10 SDK and Node.js 24. Start only the database, then run each part with live reload:

```bash
docker compose up --wait migrate database
dotnet run --project api/src/Host     # http://localhost:5080
cd web && npm ci && npm start         # http://localhost:4200
```

In this setup, no external service is configured: the medication search uses its fallback, and deliveries wait.

| Check | Command |
| --- | --- |
| API tests (needs Docker) | `cd api && dotnet test` |
| Web tests, types, and lint | `cd web && npm test && npm run typecheck && npm run lint` |
| API contract, after an endpoint changes | `cd api && UPDATE_CONTRACTS=1 dotnet test`, then `cd web && npm run api:generate` |
| Formatting | `cd api && dotnet format`, `cd web && npm run format` |
| The demo in a browser, against the running system | `cd web/e2e && npx playwright install && npm run e2e -- --project demo` |
| All other browser tests, with `DEMO_WORKSPACES=false` | `npm run e2e -- --project phone --project iphone --project firefox` |
| Load, with `DEMO_WORKSPACES=false` | `DURATION=1m load/run.sh target` |
| Documentation | `python3 scripts/check-docs.py` |

To add a migration: `cd api && dotnet tool restore && dotnet ef migrations add <Name> --project src/Modules/<Module> -o Persistence/Migrations`.

## Documentation

| Document | Question it answers |
| --- | --- |
| [Vision and scope](docs/01-vision-and-scope.md) | What are we building, for whom, and what is excluded? |
| [Requirements](docs/02-requirements.md) | What must it do, and how well? |
| [Architecture](docs/03-architecture.md) | What are the parts, and where does data live? |
| [Form definition](docs/04-form-definition.md) | What is the contract between backend and frontend? |
| [API](docs/05-api.md) | Which endpoints exist, and how do they behave? |
| [Observability](docs/06-observability.md) | What do we log, measure, trace, and audit? |
| [Security and privacy](docs/07-security-and-privacy.md) | How are answers protected? |
| [Scalability](docs/08-scalability.md) | What load do we target, and how do we grow? |
| [Testing](docs/09-testing.md) | How do we know it works? |
| [Roadmap](docs/10-roadmap.md) | In which order do we build, and when is a phase done? |
| [Decisions](docs/11-decisions.md) | What did we choose, why, and what is still open? |
| [Integrations](docs/12-integrations.md) | How do we call external services without stopping the flow? |
| [FHIR conformance](docs/13-fhir-conformance.md) | How does the contract differ from FHIR R4? |
| [Runbooks](docs/14-runbooks.md) | An alert arrived. What now? |
| [Load tests](docs/15-load-tests.md) | How much load does it carry, and what breaks first? |
| [Accessibility](docs/16-accessibility.md) | Who can use it, and what is still open? |
| [Deployment](docs/17-deployment.md) | How does the demo run on a server, and how does it come back after a fault? |

## Licence

[MIT](LICENSE)
