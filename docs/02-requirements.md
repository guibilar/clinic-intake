# Requirements

Each requirement has a stable ID and is delivered in one [roadmap](10-roadmap.md) phase. **Must** is needed for the end result. **Should** can be dropped if a phase grows too large.

## Functional

### Patient intake

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| INT-1 | A patient can choose a specialty and start its active form. | Must | 3 |
| INT-2 | The form supports text, number, date, yes/no, single choice, and multiple choice. | Must | 3 |
| INT-3 | Questions and sections appear or disappear according to earlier answers. | Must | 3 |
| INT-4 | Each top-level section is one step, with progress shown. Fully disabled steps are skipped. | Must | 3 |
| INT-5 | Answers save automatically, and the save state is visible. | Must | 3 |
| INT-6 | A patient can continue later in the same browser until the session expires. | Must | 3 |
| INT-7 | A patient can review all answers before submitting. | Must | 3 |
| INT-8 | A submitted response is read-only. | Must | 3 |
| INT-9 | A failed save is retried without losing typed answers while the page is open. | Must | 3 |
| INT-10 | An unknown question type shows a clear fallback, and submission is blocked if that question is required. | Must | 3 |

### Forms and versions

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| VER-1 | A response keeps the form version it started with. | Must | 3 |
| VER-2 | An admin can create and edit a draft without affecting patients. | Must | 4 |
| VER-3 | Publishing validates the draft and creates an immutable, numbered version. | Must | 4 |
| VER-4 | An admin can make any earlier published version active again (rollback). | Must | 4 |
| VER-5 | A form can include a shared section, pinned to an exact section version. | Must | 4 |
| VER-6 | After publishing a section, an admin sees the affected forms and can publish updates for all of them in one action. | Must | 4 |
| VER-7 | Two admins editing one draft cannot silently overwrite each other. | Must | 4 |

### Studio

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| STU-1 | An admin can add, edit, reorder, and remove sections and questions. | Must | 5 |
| STU-2 | An admin can set visibility conditions and validation limits. | Must | 5 |
| STU-3 | A live preview uses the same renderer as the patient form. | Must | 5 |
| STU-4 | Problems are shown beside the item that causes them. | Must | 5 |
| STU-5 | An admin can compare a draft with the active version. | Must | 5 |
| STU-6 | An admin can view and edit the definition as JSON. | Should | 5 |

### Clinician summary

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| SUM-1 | A clinician can list submitted responses and filter by specialty, date, and flag. | Must | 6 |
| SUM-2 | A response shows each answer with the question text from its own version. | Must | 6 |
| SUM-3 | Rules in the definition flag answers, and flagged answers appear first. | Must | 6 |
| SUM-4 | A clinician can mark a response as reviewed. | Must | 6 |
| SUM-5 | A response can be exported as a FHIR R4 `QuestionnaireResponse`. | Must | 6 |

### Access and audit

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| ACC-1 | A patient can access only their own response, without an account. | Must | 3 |
| ACC-2 | Staff sign in, with separate admin and clinician roles. | Must | 4 |
| ACC-3 | Data belongs to one workspace and is never visible from another. | Must | 3 |
| ACC-4 | Each response read by staff, submission, review, publish, and rollback creates an audit entry. | Must | 6 |
| ACC-5 | An admin can view the audit log. | Must | 6 |

### Integrations

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| EXT-1 | A patient can search for a medication by name and select a coded result. | Must | 7 |
| EXT-2 | If the search is slow or unavailable, the patient can enter free text and continue. | Must | 7 |
| EXT-3 | Each submitted response is delivered to the health record system without delaying the patient. | Must | 7 |
| EXT-4 | A failed delivery is retried automatically, survives a restart, and creates no duplicate record. | Must | 7 |
| EXT-5 | An admin can see delivery status and attempts, without answers, and retry a failed delivery. | Must | 7 |
| EXT-6 | A simulator can make each external service slow, failing, or rejecting. | Must | 7 |

### Public demo

| ID | Requirement | Priority | Phase |
| --- | --- | --- | --- |
| DEM-1 | Each visitor gets a temporary, seeded workspace. | Must | 9 |
| DEM-2 | A visitor can switch between patient, admin, and clinician in one click. | Must | 9 |
| DEM-3 | A demo workspace and its data are deleted 24 hours after creation. | Must | 9 |
| DEM-4 | Every page says that this is a demo and that real health data must not be entered. | Must | 3 |
| DEM-5 | A visitor can change the simulator mode for their own workspace only. | Must | 9 |

## Quality

These are targets. The table after them has what phase 8 measured.

| ID | Requirement | Phase |
| --- | --- | --- |
| NFR-1 | **Latency:** at the target load, server p95 is below 100 ms for definition reads and below 200 ms for saves. | 8 |
| NFR-2 | **Capacity:** the system supports 500 concurrent patients, with an error rate below 0.1%. | 8 |
| NFR-3 | **Scale-out:** any API instance can serve any request, and one instance can stop without losing accepted answers. | 8 |
| NFR-4 | **Durability:** a save is confirmed only after the database commits it. | 3 |
| NFR-5 | **Recovery:** the public demo can be rebuilt from migrations and seed data. A backup restore is tested. | 9 |
| NFR-6 | **Accessibility:** patient pages meet WCAG 2.2 AA, checked automatically and by hand with a keyboard and a screen reader. | 8 |
| NFR-7 | **Frontend size:** the initial patient JavaScript is at most 200 KB compressed and contains no studio code. | 3 |
| NFR-8 | **Privacy:** logs, metrics, and traces contain no answers, names, or access tokens. A test enforces this. | 3 |
| NFR-9 | **Traceability:** an error shown to a user has an ID that finds its trace and logs. | 1 |
| NFR-10 | **Consistency:** C# and TypeScript engines give identical results for every shared fixture. | 2 |
| NFR-11 | **Compatibility:** a released definition format stays readable. Breaking changes need a new format version. | 2 |
| NFR-12 | **Setup:** one documented command starts the full system locally. | 1 |
| NFR-13 | **Isolation:** with both external services down, saves and submissions still meet NFR-1 and NFR-2. | 8 |

### Measured in phase 8

| ID | Result |
| --- | --- |
| NFR-1 | Met: p95 is 1.7 ms for definition reads and 8.5 ms for saves. |
| NFR-2 | Met: 500 patients for 30 minutes, and no request of 99,444 failed. |
| NFR-3 | Met: one of two instances was stopped and killed, without a failed request or a lost save. |
| NFR-6 | **Partly met.** Automatic, keyboard, and layout checks pass. A person with a real screen reader has not tried it. See [Accessibility](16-accessibility.md). |
| NFR-13 | Met: with both external services down for 30 minutes, p95 is 7.3 ms for saves, and no request failed. |

### Checked in phase 9

| ID | Result |
| --- | --- |
| DEM-1 to DEM-3, DEM-5 | Met. A browser test follows each step of the guide in a new workspace. |
| NFR-5 | Met on one machine: a backup was restored into a running system and into an empty one. See [Deployment](17-deployment.md). |

The [load tests](15-load-tests.md) have the machine, the method, and the limits of these numbers.
