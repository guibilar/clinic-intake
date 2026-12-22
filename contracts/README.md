# Contracts

What the backend and every client agree on. The API tests, the web tests, and both rule engines read these files.

| Path | Contents |
| --- | --- |
| `form-definition.schema.json` | The shape of a published form |
| `forms/<slug>/<version>.json` | The seeded forms. A published version never changes; add a new file instead. |
| `sections/<slug>/<version>.json` | The seeded shared sections: a title and its questions. The same rule applies. |
| `openapi.json` | The API, generated from its code. A test keeps it current, and the web types come from it. Do not edit. |
| `fixtures/evaluation/` | Answers with the expected enabled items, errors, and flags. Written by hand. |
| `fixtures/definitions/shape.json` | Documents that the schema and the server must accept or reject |
| `fixtures/definitions/rules.json` | Forms with a valid shape, and the rules they break |
| `fixtures/generated.json` | Random forms with the results of the TypeScript engine. Do not edit. |

To change a rule: change the [document](../docs/04-form-definition.md), add a case by hand, see both engines fail, then change both. Afterwards, run `npm run fixtures:generate -w @clinic-intake/form-engine` in `web/`. Never correct a hand-written case only to make an engine pass.

Flags and definition rules run on the server only, so the TypeScript engine ignores those cases.
