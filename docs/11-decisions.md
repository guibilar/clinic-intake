# Decisions

All decisions below were **accepted** at the end of phase 0. A changed decision gets a new entry; the old entry stays and links to it.

| ID | Decision | Why | Cost we accept |
| --- | --- | --- | --- |
| D1 | One repository for frontend, backend, and contracts | A contract change is one pull request | CI needs path filters |
| D2 | Modular monolith | Simple transactions and operation | Modules scale together |
| D3 | A FHIR R4 subset instead of a custom format | Known, documented model with a clear domain fit | More verbose JSON |
| D4 | Two engines with shared fixtures | Quick feedback in the browser, authority on the server | Each rule is written twice |
| D5 | Published versions are immutable and complete | Safe history, simple caching, old forms keep working | Some duplicate storage |
| D6 | Rollback moves a pointer | Immediate and reversible | The active version is not always the newest |
| D7 | Shared sections are pinned, never updated silently | Staff always know what patients see | An extra publishing step |
| D8 | Answers in one `jsonb` document | Forms change without table changes | Reporting across answers is harder |
| D9 | Autosave sends the full document | Simple, and safe to repeat | More bytes than a partial update |
| D10 | No Redis or message broker at first | No measured need | Rate limits are per instance |
| D11 | Structured editor instead of drag and drop | Accessible and faster to build | Less impressive in a screenshot |
| D12 | Workspace isolation from phase 3 | Hard to add safely later | Every table and test must consider it |
| D13 | Angular main client, small React renderer | One full product, and proof of independence | Two UI toolchains |
| D14 | Two integrations with different patterns | Shows both waiting for a service and working without it | One more module and a simulator |
| D15 | PostgreSQL outbox for deliveries | Atomic with the submission, no new infrastructure | We write the lease and retry logic |
| D16 | Medication search uses `open-choice` | Free text is a valid answer, so the fallback needs no special case | Some answers are not coded |
| D17 | Simulated health record system | Failures can be shown on demand, with no data sent to a third party | It does not prove compatibility with a real product |
| D18 | Name `clinic-intake`, MIT licence, public repository (closes O1 to O3) | Clear name, simple reuse, and a visible process | The history must stay presentable |
| D19 | One all-in-one telemetry container for local use | One service instead of five | Not a production setup; see D49 |
| D20 | `!=` is true for an unanswered question | Same meaning as FHIR R4, so other FHIR tools agree with us | It can surprise authors; the studio must explain it |
| D21 | Definition rules and flags only on the server (narrows D4) | Browsers receive only published forms, and never see flags | The studio asks the API to validate |
| D22 | Native controls with own styles, without Angular CDK (closes O4) | Radio buttons, check boxes, and date fields are accessible without a library | The look of the date field depends on the browser |
| D23 | `Sec-Fetch-Site` and `SameSite` instead of anti-forgery tokens | No token to store, send, or renew; all current browsers send the header | A very old browser has only `SameSite` |
| D24 | One session is one response | A patient needs no account, and a shared device keeps no history | Starting another form ends access to the first |
| D25 | Staff sessions in the database, and only the password hash of ASP.NET Core Identity | One kind of session for all users, immediate sign-out, and no shared encryption keys between instances | One query for each staff request; no password reset or second factor |
| D26 | A draft is only a title and items | An author cannot set a wrong version or address | The server has to complete the form |
| D27 | A bulk publish starts from the active version, not from the draft | Unfinished work never reaches patients | Each version also stores its source |
| D28 | The server accepts a date up to today in UTC+14 | It never refuses the correct date of a patient, whose time zone it does not know | A changed client can send a date that is one day too late |
| D29 | The JSON text of a draft is the only state of the studio | Four views cannot disagree, and unknown content is never lost | The page reads the text again after each change |
| D30 | The ID and the type of an item are fixed in the studio | A `linkId` keeps its meaning forever, and conditions depend on the type | To change the type, an admin adds a new question or uses the JSON view |
| D31 | The studio shows flags, but edits them only as JSON | No requirement asks for it, and the studio must not grow without end | An admin needs the JSON view for a flag |
| D32 | The list of responses shows only the number of flags | A list without answers needs no audit entry, so the log shows real reads only | A clinician opens a response to see why it has a flag |
| D33 | A module writes its audit entry into its own open transaction | An action and its entry exist together or not at all | The audit module gets a database connection from its caller |
| D34 | Tests validate exports with the FHIR implementation of Firely | It is independent of our code and has the official R4 definitions | A larger test dependency; it does not run in production |
| D35 | The browser turns the days of a filter into points in time | Only the browser knows the time zone of the clinician | Two clinicians in different time zones can see different lists for one day |
| D36 | The delivery worker runs in the API process | One process to deploy; the lease already allows several workers | Deliveries share the CPU of the API until it becomes a separate process |
| D37 | A circuit counts only failures, not refusals | A service that answers 422 works, and a pause does not help | A wrong payload is not slowed down |
| D38 | The medication search asks for whole words | The real search has no prefix search; its name list has no codes and would need its own index | No results while the patient is still in the middle of a word |
| D39 | The search text counts as an answer while the patient types | Nobody loses an answer because they did not press a button | A half-typed name can be saved, and the clinician sees that it has no code |
| D40 | A search without a result is not stored in PostgreSQL | The text can be something private and not a medication | Such a text is searched again after a restart or on another instance |
| D41 | Both clients share the code that needs no framework, in `form-view` | Two copies of an error text or a date format drift apart | The React client proves less about a client that is written from zero |
| D42 | The React client has one page and one save | It proves the contract, and a second full client gives no new knowledge | It has no autosave, no review, and no browser reports. The browser asks before the patient leaves the page and loses the answers |
| D43 | Browser reports are not authenticated, but strictly limited | An error can happen before a session exists | Somebody can invent reports; the runbook says so |
| D44 | An alert for a silent API | The other alerts use metrics of the API, and see nothing when all instances are down | A broken collector also triggers it |
| D45 | A demo workspace is a complete seeded copy, and starts only after a click | Visitors can change everything, and a search engine creates nothing | Each start writes about 20 rows |
| D46 | The role switch is a page, `/as/admin`, and not a button | The question about unsaved changes works as for any link, and the guide can link to a role | A shared link changes the role of its reader, which matters only in the demo |
| D47 | The cleanup is its own process with its own database role | An error in the API cannot delete the data of a visitor | One more container |
| D48 | Rate limits in the memory of the API | One instance is enough for the demo, and Redis would be one more part | Not exact with several instances |
| D49 | The demo server also runs the all-in-one telemetry container, without a public port | The dashboards and alerts are a part of the demo, and one server stays cheap | It sees nothing when the whole server is down, so an outside check is needed |
| D50 | One server with Docker Compose | It costs little, and it is the system that the tests already use | A new version means a few seconds without service |

## Open decisions

| ID | Question | Proposal | Needed before |
| --- | --- | --- | --- |
| O5 | Hosting provider and monthly budget | Any provider with a Linux server with 2 cores and 4 GB of memory, as in [Deployment](17-deployment.md) | The public URL |

## Main risks

| Risk | Response |
| --- | --- |
| The studio grows without end | Fixed requirements; the JSON view is the first item to drop |
| The definition becomes a programming language | No expressions; new rule features need a decision entry |
| The two engines drift apart | Shared fixtures and generated cases |
| The project stops before it is finished | Phases 3 and 4 already form a complete portfolio piece |
| Visitors treat it as medical software | Clear labels, neutral flags, invented data only |
