---
name: committing-and-merging
description: Use when committing, writing a commit message, starting work on a feature or fix, creating a branch, or merging a branch into main in thelastgate-player-api.
---

# Committing and merging

## Overview

Each commit on `main` is one squash merge. Its message lists what changed **as a client of the API would see it**: the game client, the website or an operator running the service. Internal work stays out of those lines.

## Branches

- All work happens on a branch made from `main`, including small fixes and housekeeping. Never commit directly to `main`.
- Name branches `<type>/<short-kebab-name>`, for example `feat/seen-items-upload` or `fix/search-paging`.

## Commits on a branch

Use the Conventional Commits format `type(scope): summary`: lower case, imperative, no full stop.

| Type | Use for |
|---|---|
| `feat` | Something new a client of the API can do or see |
| `fix` | Something a client noticed was wrong, now right |
| `perf` | Faster for a client |
| `refactor`, `test`, `docs`, `build`, `chore` | Internal work, tests, tools, configuration |

The scope is optional. Pick it from the area being changed: `upload`, `merge`, `search`, `schema`, `api`.

A commit message is normally just the header line. Add a prose body only when a header can't begin to explain the work, for example a merge-rule subtlety or a trade-off a reviewer would otherwise question. Never restate the header, list files or describe the diff. Commits carry no `Co-Authored-By` trailer.

## Squash merging into main

Merge only after the user has confirmed the piece works and clearly says to merge.

Write the message to a file in the scratchpad first, then:

```powershell
git switch main
git merge --squash feat/seen-items-upload
git commit -F <that message file>
git branch -D feat/seen-items-upload   # -D: git doesn't treat squashed branches as merged
```

- **Line 1** is the most important change for clients of the API.
- **Each further change** a client would notice gets its own `type(scope): summary` line at the **bottom** of the body.
- Write those lines in a client's words, for example "search items by stat range". Don't write implementation words such as "add Dapper query".
- A problem the branch created and then fixed itself gets no line.
- Put `!` after the type (`feat!:`) only when the user says a change breaks the API.

## Common mistakes

| Mistake | Fix |
|---|---|
| `git merge --no-ff` into main | Always `--squash`. |
| Listing every branch commit in the squash message | List what a client would notice. |
| Committing `docs/superpowers/` or `test.md` | They stay local and are ignored. |
