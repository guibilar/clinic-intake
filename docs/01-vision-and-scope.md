# Vision and scope

## Problem

Clinic intake forms differ by specialty and change often. When each form is hardcoded, a new question needs a developer, a release, and care for patients who are halfway through the old form.

## Vision

The backend owns the form. A clinic admin edits and publishes it, and every client renders the result. A clinician can always see each answer next to the exact question the patient was asked.

## Users

| User | Goal |
| --- | --- |
| **Patient** | Complete the intake on a phone, pause, and continue later |
| **Clinic admin** | Change forms safely, without a developer |
| **Clinician** | Read the answers quickly and notice the important ones |
| **Portfolio visitor** | Understand the idea within a minute, without creating an account |

## Demo story

This is the desired end result.

1. A patient chooses Cardiology or Dermatology. The same application shows different forms.
2. The patient answers "yes" to "Do you smoke?" and follow-up questions appear.
3. An admin adds an allergy question and publishes version 2.
4. A new patient sees version 2. A patient with an open form stays on version 1.
5. A clinician opens a summary with the questions, answers, and flags.
6. The admin rolls back, and new patients see version 1 again.
7. The admin makes the external health record system fail. A patient still submits, and the delivery completes after the system recovers.

## In scope

- Patient intake, form studio, and clinician summary
- Two seeded specialties and one shared "Medications" section
- Versions, publishing, rollback, flags, and an audit log
- An Angular client, plus a small React renderer that proves the contract is client-independent
- Medication search through a public API, and delivery to a simulated health record system
- A public demo with an isolated workspace for each visitor

## Out of scope

- Real patient data, or a connection to a real health record system
- Diagnosis, risk scores, or treatment advice
- Regulatory compliance claims, such as HIPAA
- A complete FHIR server
- Appointments, payments, email, SMS, and file uploads
- Drag and drop editing, offline use, and forms in several languages

## Success criteria

- A question can be added and published with no code change or deployment.
- An external outage never prevents a patient from saving or submitting.
- Both clients render every seeded form from the same definitions.
- The load targets in [Scalability](08-scalability.md) are met, with published results.
- A visitor can complete the demo story without help.
