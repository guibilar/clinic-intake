# Form definition

This is the contract between the backend and every client. It is a restricted subset of the HL7 FHIR **R4** `Questionnaire`. Answers use the matching subset of `QuestionnaireResponse`.

The machine-readable JSON Schema is a phase 2 deliverable. Until then, this document is the source.

## Supported fields

| Level | Fields |
| --- | --- |
| Questionnaire | `resourceType`, `url`, `version`, `title`, `status`, `item`, `extension` |
| Item | `linkId`, `type`, `text`, `required`, `repeats`, `maxLength`, `answerOption`, `enableWhen`, `enableBehavior`, `item`, `extension` |

Any other field is rejected on publish, so authors never think an ignored rule is active.

## Question types

| Product name | FHIR `type` | Notes |
| --- | --- | --- |
| Section | `group` | Top level: one step. Nested: a visual group. |
| Information | `display` | Text only, no answer |
| Text | `string` / `text` | One line / several lines |
| Number | `integer` / `decimal` | Limits through extensions |
| Date | `date` | Full date only |
| Yes/no | `boolean` | No answer is different from "no" |
| Single choice | `choice` | `answerOption.valueCoding` |
| Search | `open-choice` | From phase 7. A coded result or free text; `repeats` allows several. |
| Multiple choice | `choice` with `repeats: true` | Several answers on one item |

## Example

```json
{
  "resourceType": "Questionnaire",
  "url": "https://example.org/clinic-intake/forms/cardiology",
  "version": "2",
  "title": "Cardiology intake",
  "status": "active",
  "item": [
    {
      "linkId": "lifestyle",
      "type": "group",
      "text": "Lifestyle",
      "item": [
        {
          "linkId": "smokes",
          "type": "boolean",
          "text": "Do you smoke?",
          "required": true
        },
        {
          "linkId": "cigarettes-per-day",
          "type": "integer",
          "text": "How many cigarettes do you smoke each day?",
          "required": true,
          "enableWhen": [
            { "question": "smokes", "operator": "=", "answerBoolean": true }
          ]
        }
      ]
    }
  ]
}
```

## Rule semantics

Both engines must follow these rules exactly.

1. Items are evaluated in document order. A condition may refer only to an **earlier** question, so cycles are impossible.
2. When an item is disabled, all its descendants are disabled.
3. A disabled question counts as unanswered in later conditions.
4. `required` applies only to enabled items.
5. Several conditions need `enableBehavior`: `all` or `any`.
6. Supported operators are `exists`, `=`, `!=`, `>`, `<`, `>=`, and `<=`. Ordering operators apply only to numbers and dates.
7. For an unanswered question, every operator except `exists` is false.
8. A search question can be used in a condition only with `exists`.
9. For multiple choice, `=` is true when at least one answer matches. `!=` is supported only for questions with a single answer.
10. Text is trimmed before validation. Text with only spaces is no answer.
11. A decimal has at most 6 decimal places and is compared as a decimal, not as binary floating point.

**To verify in phase 2:** compare rules 7 and 9 with the R4 operator definitions. Document any difference in the FHIR conformance notes.

## Disabled answers

The client keeps a disabled answer in memory, so it returns if the patient changes their mind. It never sends that answer. The server rejects a save or submission that contains one.

## Limits

| Limit | Value |
| --- | --- |
| Items in one form | 300 |
| Nesting depth | 4 |
| Options in one question | 100 |
| Conditions on one item | 10 |
| Definition size | 256 KB |
| Answer document size | 128 KB |

These limits bound evaluation cost and storage. Requests above them are rejected.

## Extensions

| Need | Approach |
| --- | --- |
| Minimum and maximum | The standard FHIR `minValue` and `maxValue` extensions |
| Shared section reference | A project extension, in drafts only; publishing removes it |
| Lookup source | A project extension with a name from a fixed server list, such as `medications`; never a URL |
| Flag rule | A project extension with a condition, severity (`info` or `important`), and message |

A flag rule reuses the `enableWhen` condition format. It evaluates its own question's answer after submission. Flag messages describe the answer, such as "Patient reports a penicillin allergy", and never suggest a diagnosis. The API does not send flag rules to patients.

## Validation on publish

Beyond the JSON Schema, publishing checks that:

- every `linkId` is unique after sections are inserted;
- every condition refers to an earlier question and uses a matching answer type and valid option;
- limits are consistent, such as minimum not above maximum;
- choice questions have options with unique codes;
- the form contains at least one question.

Every error contains a stable code, a message, and the `linkId`.

## Changing the format

- Published definitions are never migrated or rewritten.
- A new optional feature must be safe for an old client: it either ignores nothing important or shows the fallback.
- A breaking change needs a new format version, and clients keep support for each version that stored responses use.
- A `linkId` keeps its meaning forever. A question with a new meaning gets a new `linkId`.
