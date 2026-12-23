# Accessibility

NFR-6: the patient pages meet WCAG 2.2 AA. This page records how each part was checked, and what is still open.

**How to read the column "Checked by":**

- **axe** runs on every patient page in each end-to-end test, in Chromium, WebKit, and Firefox.
- **Test** is a test in [`accessibility.spec.ts`](../web/e2e/tests/accessibility.spec.ts) or [`patient-intake.spec.ts`](../web/e2e/tests/patient-intake.spec.ts) that uses the real pages.
- **Review** means that the page and its code were read against the criterion.

## Open points

| Point | State |
| --- | --- |
| A person with a real screen reader | **Not done.** The names, roles, states, and announcements were checked in the accessibility tree of the browser. This does not replace NVDA with Firefox, or VoiceOver on an iPhone. The script below takes about 15 minutes. |
| 1.3.5 Identify input purpose | **Not met** for "What is your date of birth?". The browser could fill it in, but the form definition has no way to say what a question is for. This needs a new optional property of the format, and phase 8 does not change the contract. |

## Checklist for the patient pages

| Criterion | Result | Checked by |
| --- | --- | --- |
| 1.1.1 Text alternatives | No picture carries information. | Review |
| 1.3.1 Structure and relations | Each question has a label, or a legend for a group. Titles have an order without gaps. | axe, test |
| 1.3.2 Meaningful order | The order in the page is the order on the screen. | Review |
| 1.3.4 Orientation | Both work. | Review |
| 1.4.1 Use of color | An error has a text, a chosen option has a mark. | Review |
| 1.4.3 Contrast of text | At least 4.5:1, in the light and the dark theme. | axe |
| 1.4.4 Text at 200% | Nothing is cut off, and nothing scrolls sideways. | Test |
| 1.4.10 Reflow | One column at 320 pixels, which is a zoom of 400%. | Test |
| 1.4.11 Contrast of controls | The borders of fields and the focus mark have at least 3:1. | Test |
| 1.4.12 Text spacing | Nothing is cut off. | Test |
| 1.4.13 Content on hover | There is none. | Review |
| 2.1.1 Keyboard, 2.1.2 No trap | A form is completed and submitted with the keyboard only, in both clients. | Test |
| 2.2.1 Time limits | A form closes 24 hours after its start. The criterion allows a limit of more than 20 hours. | Review |
| 2.4.1 Skip blocks | Each new page puts the focus on its title, after the header. | Test |
| 2.4.2 Page titles | Each step has its own. | Test |
| 2.4.3 Focus order | Follows the questions. After an error, the focus goes to the first wrong answer. | Test |
| 2.4.6 Titles and labels | Each question is its own label. | Review |
| 2.4.7 Visible focus, 2.4.11 Focus not hidden | Each stop of the Tab key has a mark, is on the screen, and is not covered. | Test |
| 2.5.3 Label in name | Buttons with more context for a screen reader start with their visible text. | axe |
| 2.5.7 Dragging | There is none. | Review |
| 2.5.8 Target size | At least 24 pixels, and 44 for the main controls. | axe |
| 3.1.1 Language | English. | axe |
| 3.2.1, 3.2.2 No surprise | Focus or input does not open another page. A follow-up question appears after the question that opens it. | Review |
| 3.2.3, 3.2.4 Consistency | Each step has the same parts at the same place. | Review |
| 3.2.6 Consistent help | The pages offer no help contact, so the criterion does not apply. | Review |
| 3.3.1 Errors, 3.3.3 Suggestions | The text says what is wrong and gives an example. It is connected to its field. | Test |
| 3.3.2 Labels and instructions | "Optional" and "Choose all that apply" are part of the label. | Test |
| 3.3.4 Prevention of errors | A review page comes before the submission, and each answer has a link back. | Test |
| 3.3.7 Redundant entry | No question asks for the same thing twice. | Review |
| 3.3.8 Sign-in | A patient does not sign in. | Review |
| 4.1.2 Name, role, value | Native fields. A single choice says that it is required or wrong. | axe, test |
| 4.1.3 Status messages | The save state, the number of search results, and problems are announced without moving the focus. "Saving…" is left out, because it would come after each answer. | Test |

The staff pages use the same parts and pass axe, but this checklist does not cover them.

## Script for a screen reader

Use the address of the demo, with a screen reader on and the screen off.

1. Start *Cardiology intake*. After each page change, you hear its title.
2. On the first step, press *Continue* without an answer. You hear the first question with its error.
3. Answer *Yes* to a question that has follow-ups. You find the new question with the next key press after the group.
4. Type "ibup" as a medication. You hear the number of results. Choose one, then remove it. You always know where you are.
5. Stop the network and change an answer. You hear that the form is not saved, and later that it is.
6. On the review page, use a link to change one answer, then come back and submit. You hear the confirmation.

Write each problem down with the page, the words that you heard, and the words that you expected.
