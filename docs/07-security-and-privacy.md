# Security and privacy

The demo stores invented data, but the design treats every answer as sensitive.

## Main threats

| Threat | Protection |
| --- | --- |
| A patient opens another patient's response | The session, not a URL ID, selects the response |
| Data leaks between workspaces | Workspace ID comes from the session; queries filter by it; tests try cross-workspace access on every endpoint |
| A visitor enters real health data | Clear warnings, no contact-detail questions in seeds, deletion after 24 hours |
| Answers leak through telemetry | Allow-listed fields and the marker test |
| A client bypasses hidden or required questions | The server evaluates every rule |
| Script injection through form text | Definitions are plain text; HTML and Markdown are not supported |
| Costly definitions or requests | Size, depth, and count limits; no expressions or regular expressions in definitions |
| The server is made to call an internal address | Fixed external hosts in configuration; definitions contain no URLs; redirects are not followed |
| Search text reveals a patient | Only the text is sent, with no IDs, and it is never logged |
| A bad external response | Size limit, strict parsing, and results shown as plain text |
| Cross-site request forgery | `SameSite` cookies, and the API refuses a change when the browser says that another site sent it (`Sec-Fetch-Site`) |
| Automated abuse of the public demo | Rate limits, workspace quotas, and expiry |

## Authentication

- **Patients** receive a random session token in a `Secure`, `HttpOnly`, `SameSite=Lax` cookie. The database stores only its hash. It expires 24 hours after the start of the form, and it ends when the same browser starts another form. Only a system without HTTPS, such as a local one, turns `Secure` off.
- **Staff** sign in with an email address and a password, which is stored as a hash of ASP.NET Core Identity. They get the same kind of session as a patient, in a separate `SameSite=Strict` cookie, for 10 hours. The server reads it for each request, so a sign-out works at once. An account accepts 10 attempts each minute and instance, and an unknown address gets the same answer as a wrong password. Accounts exist only when `Demo:StaffPassword` is set during a migration.
- **Demo visitors** receive a random token for their own workspace, in a cookie like the one of a patient. It ends after 24 hours. They can switch roles only inside it, and these workspaces have no passwords at all.

## Authorization

| Action | Patient | Clinician | Admin |
| --- | --- | --- | --- |
| Fill own response | Yes | No | No |
| Read submitted responses | Own only | Yes | No |
| Mark as reviewed | No | Yes | No |
| Edit and publish forms | No | No | Yes |
| View and retry deliveries | No | No | Yes |
| Read the audit log | No | No | Yes |

Each endpoint states who can use it, and a test fails when one does not. An admin cannot read answers, because form editing does not need them. When the session of a clinician ends, the page removes the answers from the screen.

## Baseline

- HTTPS everywhere, with HSTS and a strict Content Security Policy
- Encryption at rest from the hosting provider
- Secrets from environment configuration, never from the repository
- Separate database roles for migrations, the application, and cleanup. The application cannot delete workspaces, forms, or responses, and the cleanup cannot read answers
- Containers without root access
- Dependency and secret scans in CI, and a scan of each image before it is published

## Limits of the public demo

| Limit | Value |
| --- | --- |
| Workspaces at the same time | 100 |
| New workspaces for one address | 10 in an hour |
| Requests of one address | 20 per second on average |
| Requests of one workspace | 5 per second on average |
| Contents of a workspace | 50 responses, 20 forms and sections, 60 versions |

A short burst can be 40 seconds of the average. An IPv6 address counts as its /64 network. The counters are in the memory of each API instance, so two instances allow twice as much, and a restart forgets them. Addresses exist only in that memory: they are in no log and no table.

The limits do not stop somebody with much patience: 10 workspaces in an hour from one address fill the demo in 10 hours. Then it refuses new visitors until workspaces end, and the panel *Workspaces in an hour* shows it.

## Deletion

The cleanup runs every 5 minutes. It deletes a workspace with all its data one minute after its end, and also old sessions and drafts. A backup can contain a deleted workspace for 3 more days, and the first page says so. After a restore, the cleanup deletes the expired workspaces again.

## What we do not claim

The project shows access control, data minimization, and auditing. It has had no compliance assessment and must not process real patient data.
