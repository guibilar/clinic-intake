# FHIR conformance notes

Definitions and answers are a restricted subset of HL7 FHIR **R4** (4.0.1). Every published form is meant to be a valid R4 `Questionnaire`. The reverse is not true: most R4 questionnaires use features that we reject.

## Where we are stricter than R4

| Topic | R4 | This project |
| --- | --- | --- |
| Item types | 17 types | 10 types |
| Top level | Any item | Sections only, because each one is a step |
| Items inside a question | Allowed | Not allowed; use a section with a condition |
| `linkId` | Any text | Lower-case letters, digits, and single hyphens |
| `text` | Optional | Required |
| Conditions | May refer to any question | Only to an earlier question |
| `required` | Also on sections | Only on questions |
| `repeats` | Also on sections and other questions | Only on choice and search questions |
| Options | Several value types, or a value set | `valueCoding` with a display text |
| `open-choice` | Options or a value set | A lookup source instead, because the list is too large and belongs to another system |
| Dates | Year or month alone is valid | Full dates only |
| Numbers | No limit on decimals | From -999,999,999 to 999,999,999, at most 6 decimal places |
| Unknown fields | Depends on the receiver | Rejected |
| Text | Any | Broken Unicode (half of a surrogate pair) is rejected by the server; JSON Schema cannot express this |

## Operators

The meaning comes from the R4 code system `questionnaire-enable-operator`.

| Operator | R4 text | Our reading |
| --- | --- | --- |
| `exists` | – | An answer exists, or does not, as `answerBoolean` says |
| `=` | "at least one answer has a value that is equal" | The same |
| `!=` | "at least no answer has a value that is equal" | No answer is equal. **It is true for an unanswered question.** |
| `>`, `<`, `>=`, `<=` | "at least no answer has a value that is greater than …" | At least one answer is greater, and so on |

The R4 text of the four ordering operators says "no answer" where its operator name says the opposite. We treat this as an editorial mistake, because a literal reading would make `>` mean "not greater".

An author who wants "answered, but not X" uses two conditions, `exists` and `!=`, with `enableBehavior` set to `all`.

## Extensions

| URL | Origin |
| --- | --- |
| `http://hl7.org/fhir/StructureDefinition/minValue`, `maxValue` | FHIR |
| `https://example.org/clinic-intake/fhir/format-version` | This project |
| `https://example.org/clinic-intake/fhir/flag-rule` | This project |
| `https://example.org/clinic-intake/fhir/not-in-future` | This project |
| `https://example.org/clinic-intake/fhir/autofill` | This project |
| `https://example.org/clinic-intake/fhir/lookup-source` | This project |

The project extensions have no published `StructureDefinition`. A general FHIR tool can keep them, but does not understand them.

## Not possible yet

- A limit cannot depend on another answer or on a number of days from today. R4 has no fixed value for "today", so `not-in-future` is an own extension.
- An option such as "None of these" does not exclude the others. FHIR has an extension for this, `questionnaire-optionExclusive`.

## Exported responses

An export is a `QuestionnaireResponse` with the status `completed`.

- `identifier` holds the ID of the response. The health record system uses it to recognize a repeated delivery.
- `questionnaire` holds the address and the version of the form, such as `…|2`.
- Items are in the order of the form, with the question text and the option labels of that version. A question without an answer is left out.
- FHIR forbids most control characters and white space at the ends of a text. The export removes them; the stored answer stays as it is.
- Flags are not part of the export, because R4 has no standard place for them.

## How it was checked

- **Forms:** the seeded forms load in an independent FHIR library (`fhir.resources`, R4B model, where `Questionnaire` has the same fields). This was a manual check in phase 2.
- **Exports:** on each test run, the R4 validator of Firely checks an export of every accepted submission in the shared fixtures, against the official definitions. A second test makes sure that it finds a wrong resource.
