# The Last Gate seen items service

An HTTP API with a Postgres database. It collects The Last Gate clients' seen-items logs, merges them into one catalogue per game server, and serves search results that match the in-game Items page.

## Reference code

- **The client** is `C:\Code\thelastgate-godot` (`jamesblack/thelastgate-godot`). It is in `external/thelastgate-godot` as a git submodule, and the service references its `TheLastGate.Core`. Core's `SeenItem`, `SeenItemKey`, `SeenItemNames`, `ItemQuery` and `ItemStatNames` (namespace `TheLastGate.Items.Seen`) define the record format, the key, name parts and search. Use them and never reimplement them. Moving to newer client rules is a deliberate submodule bump.
- Changes the service needs in Core are made in the client repo, under that repo's own rules, then picked up with a submodule bump.

## Build and run

```powershell
git submodule update --init
git config core.hooksPath .githooks
dotnet tool restore
docker compose up -d
dotnet build SeenItemsService.sln
dotnet test
sh tools/check-code-cleanup.sh
docker build -t seenitems-api .   # the image Dokploy builds; needs the submodule checked out
```

The tests start their own Postgres through Testcontainers, so Docker must be running.

## Rules

- **Privacy:** store no uploader identity, whether account, character, IP, user agent or upload ID, and never log request bodies. An IP lives only in the rate limiter's memory.
- **Served data is untrusted text:** every record passes the upload validator before it is stored, Postgres `CHECK` constraints repeat the structural rules, and responses are JSON only, with fixed size limits.
- **Merging** gives the same result whatever order uploads arrive in, and re-sending an upload changes nothing. Each upload merges in one transaction.
- After cloning, run `git config core.hooksPath .githooks` once. The pre-commit hook runs `tools/check-code-cleanup.sh`, which rejects C# that JetBrains' Full Cleanup would still change, using the settings in `.editorconfig`. It leaves its changes in the working tree to review and stage.
- Dependencies must not need a licence key, even a free one.

## Working style

- Work on a branch, use Conventional Commits, and squash-merge into `main` only when the user clearly says to merge. The `committing-and-merging` skill (`.claude/skills/`) has the details.
- Plans and specs from superpowers skills (`docs/superpowers/`, `.superpowers/`) and the implementation guide `test.md` stay local and are never committed. They are listed in `.gitignore`.
