# Todo archiver

One service of a system spread over several repositories. The orchestrator repository runs them together
and holds the end-to-end tests.

Run `./check` before calling a change done. CI runs the same script, and it must pass to merge. Do not weaken
or remove a test to make it pass; if a test is wrong, say so and explain why.

- `src/TodoArchiver/ArchiverWorker.cs` is the whole service: poll the API, archive what was completed long
  enough ago.
- `tests/TodoArchiver.Tests` runs the worker against a fake API. Keep the fake's JSON the same as what the real
  API sends.
- It has no database access. Everything goes through the API.

## Contract

It uses `GET /api/todos` and `POST /api/todos/{id}/archive`. The API is released separately, so do not rely on
an endpoint or field before it is on the API's main branch.
