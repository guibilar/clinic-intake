# Form definition

This is the contract between the backend and every client. It is a restricted subset of the HL7 FHIR **R4** `Questionnaire`. Answers use the matching subset of `QuestionnaireResponse`.

[`contracts/form-definition.schema.json`](../contracts/form-definition.schema.json) defines the exact shape. This document defines the rules between items. [FHIR conformance notes](13-fhir-conformance.md) lists the differences from the standard.

## Supported fields

| Level | Fields |
| --- | --- |
| Questionnaire | `resourceType`, `url`, `version`, `title`, `status`, `item`, `extension` |
| Item | `linkId`, `type`, `text`, `required`, `repeats`, `maxLength`, `answerOption`, `enableWhen`, `enableBehavior`, `item`, `extension` |

Any other field is rejected on publish, so authors never think an ignored rule is active. Only sections contain items. `repeats` is only for choice and search questions, and `required` is only for questions. Information has neither field, not even with the value `false`.

## Question types

| Product name | FHIR `type` | Notes |
| --- | --- | --- |
| Section | `group` | Top level: one step. Nested: a visual group. |
| Information | `display` | Text only, no answer |
| Text | `string` / `text` | One line / several lines |
| Number | `integer` / `decimal` | Limits through extensions |
| Date | `date` | Full date only. Limits through extensions |
| Yes/no | `boolean` | No answer is different from "no" |
| Single choice | `choice` | `answerOption.valueCoding` |
| Search | `open-choice` | A coded result or free text; `repeats` allows several, and `maxLength` limits the text. It needs exactly one lookup source. |
| Multiple choice | `choice` with `repeats: true` | Several answers on one item |

## Example

```json
{
  "resourceType": "Questionnaire",
  "url": "https://example.org/clinic-intake/forms/cardiology",
  "version": "2",
  "title": "Cardiology intake",
  "status": "active",
  "extension": [
    {
      "url": "https://example.org/clinic-intake/fhir/format-version",
      "valueInteger": 1
    }
  ],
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
7. For an unanswered question, `=` and the ordering operators are false. `!=` is **true**, as in FHIR.
8. A search question can be used in a condition or a flag only with `exists`. A coded answer must have the system of the lookup source, a code in its format, and a display text of at most 300 characters. The engine does not check that the code exists.
9. For multiple choice, `=` is true when at least one answer matches, and `!=` is true when none does.
10. Text is trimmed before validation, and compared with letter case. Text with only spaces is no answer. Length counts UTF-16 units, as in JavaScript.
11. A number is from -999,999,999 to 999,999,999, and a decimal has at most 6 decimal places. Within these limits, JavaScript and C# compare numbers identically.
12. An answer counts in conditions when it has a readable value of the right type, even if it breaks a limit. For example, a number above the maximum counts, and a date that does not exist does not.
13. "Today" is the date where the patient is, and the client knows it. The server does not, so it accepts each date that has started somewhere on Earth (UTC+14).
14. Each question gives at most one error: the first one found. Limits are checked in the order of the extensions.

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

A new version cannot contain hidden control characters in its texts, because FHIR forbids them. They usually come with text from a word processor. Only a publication checks this, so an older version stays readable.

## Extensions

| Need | Approach |
| --- | --- |
| Minimum and maximum | The standard FHIR `minValue` and `maxValue` extensions |
| No future date | A project extension on a date question, `not-in-future` with the value `true` |
| Filled by the browser | A project extension on a date question, `autofill` with the value `bday`: the date of birth of the patient |
| Shared section reference | A project extension, in drafts only; publishing removes it |
| Lookup source | A project extension, `lookup-source`, with a name from a fixed server list, such as `medications`; never a URL |
| Format version | A project extension on the form, now `1` |
| Flag rule | A project extension on a question, with a condition, severity (`info` or `important`), and message |

A flag rule reuses the `enableWhen` condition format. It evaluates its own question's answer after a submission without errors. Flag messages describe the answer, such as "Patient reports a penicillin allergy", and never suggest a diagnosis. The API does not send flag rules to patients.

## Drafts and shared sections

A draft has only a `title` and the `item` list. The server adds the other fields on publish: `url`, `version`, `status`, and the format version. A draft can be incomplete, because only a publication checks its items.

A shared section is a list of questions with a title. A draft uses one exact version of it:

```json
{
  "linkId": "medications",
  "type": "group",
  "extension": [
    {
      "url": "https://example.org/clinic-intake/fhir/shared-section",
      "valueCanonical": "https://example.org/clinic-intake/sections/medications|2"
    }
  ]
}
```

The text and the questions come from the section. The reference can also have `enableWhen` and `enableBehavior`, and no other field. A condition in a section can refer only to questions of the same section, and a section cannot contain another one.

## Validation on publish

Beyond the JSON Schema, publishing checks that:

- every `linkId` is unique after sections are inserted;
- every condition refers to an earlier question and uses a matching answer type and valid option;
- limits are consistent, such as minimum not above maximum;
- choice questions have options with unique codes, and search questions have one known lookup source;
- the top level contains only sections, and every section has items;
- the form contains at least one question.

Every error contains a stable code and, when one item causes it, the `linkId`. An unknown field or a wrong JSON type stops the reading of the whole form, so that error names no item. While an item has a wrong shape, the rules between items are not checked. The client turns the code into a message.

## Changing the format

- Published definitions are never migrated or rewritten.
- A new optional feature must be safe for an old client: it either ignores nothing important or shows the fallback.
- A breaking change needs a new format version, and clients keep support for each version that stored responses use.
- A `linkId` keeps its meaning forever. A question with a new meaning gets a new `linkId`.
