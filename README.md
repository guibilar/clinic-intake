# Clinic Intake

A patient intake application whose forms are defined by the backend. Clinic staff change a form, publish it, and patients see the new version without a frontend release.

> **Status: planning.** This repository contains documentation only. No application code exists yet.
>
> **Demo software.** Use invented patients only. This is not a medical device, gives no medical advice, and makes no compliance claim.

## What it demonstrates

- **Server-driven UI:** the API sends a form definition; the client renders it from a fixed set of components.
- **Safe change:** published versions never change, open forms keep their version, and a rollback takes one action.
- **One set of rules, two runtimes:** the C# and TypeScript rule engines pass the same test fixtures.
- **Failure isolation:** the intake keeps working when an external service is slow or down.
- **A real standard:** definitions and answers use a documented subset of HL7 FHIR R4.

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
