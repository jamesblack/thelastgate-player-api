# The Last Gate seen items service

An HTTP API with a Postgres database. The game client uploads the items it has seen, the service merges them into one catalogue per game server, and it serves search results that match the in-game Items page. Keys, name parts and search rules come from the client's `TheLastGate.Core`, which is a git submodule.

## Running locally

```sh
git submodule update --init
git config core.hooksPath .githooks
dotnet tool restore
docker compose up -d
dotnet run --project src/SeenItems.Api
```

The service creates and migrates its tables on start. `dotnet test` starts its own Postgres through Testcontainers, so Docker must be running.

## Configuration

Standard ASP.NET Core configuration. In production, set keys through environment variables, with `__` for `:` (for example `ConnectionStrings__Catalogue`).

The connection string has no default: the service refuses to start without `ConnectionStrings__Catalogue`. `dotnet run` gets the development value for the `docker compose` database from `src/SeenItems.Api/Properties/launchSettings.json`.

| Key | Default | Meaning |
|---|---|---|
| `ConnectionStrings:Catalogue` | None | Postgres connection string, as `Host=...;...` or a `postgresql://` URL. Required. |
| `Servers` | `["tlg.abyss.codes_5555"]` | Allow-list of server IDs. Any other ID in a URL gets 404. |
| `Limits:SpriteMaxExclusive` | `133072` | `sprite` must be in `[0, SpriteMaxExclusive)`. Cannot exceed the default. |
| `RateLimit:PermitLimit` | `30` | Uploads allowed per client in each window. A client is an IPv4 address or an IPv6 /64. |
| `RateLimit:WindowSeconds` | `600` | Length of the rate-limit window. |
| `Proxy:KnownProxies` | None | Extra proxy addresses whose `X-Forwarded-For` is trusted (`Proxy__KnownProxies__0`, ...). Loopback is always trusted. |
| `Proxy:ClientHeader` | `X-Forwarded-For` | Header that carries the client address. Set it when a proxy in front of the trusted one passes the client in its own header (`Proxy__ClientHeader`). |
| `Proxy:KnownNetworks` | None | Proxy networks in CIDR form, for a proxy whose address changes, such as Traefik on Dokploy (`Proxy__KnownNetworks__0`, ...). |

## API

Every response has `X-Content-Type-Options: nosniff`. Responses with a body are `application/json`. `404` (including an unknown `{serverId}`, which must be in `Servers`) and `429` have an empty body. A server error is `500 {"error":"internal error"}`.

### `GET /health`

`200 {"status":"ok"}` when the database answers. `503 {"status":"unavailable"}` when it does not. It is not rate-limited.

### `POST /v1/servers/{serverId}/seen-items`

Uploads records. The body is JSON, optionally gzip-compressed with `Content-Encoding: gzip`, at most 5 MiB after decompression:

```json
{ "version": 1, "data": { "items": [ { "key": "7fae3710...", "name": "The Ramsay", "statsKnown": false,
  "description": "", "stats": [], "effects": [], "otherLines": [], "canBe": [], "blessings": ["Osiris"],
  "firstSeen": "2026-12-06T17:18:42.2113912+00:00", "lastSeen": "2026-12-06T17:18:42.2113912+00:00",
  "sprite": null, "prefix": "", "baseName": "The Ramsay", "suffix": "" } ] } }
```

Each record is validated on its own and the valid ones are merged in one transaction. Re-sending an upload changes nothing. At most 20,000 records, and `version` must be 1. The uploaded `prefix`, `baseName` and `suffix` are ignored: the service recomputes them from `name` with Core's rules. A record is rejected unless all of these hold:

- `key`, `name`, `description`, `stats`, `effects`, `otherLines`, `canBe` and `blessings` are not null, nor is any list entry or a stat's `name`, `kind` or `rankName`. `key` is the record's key, as Core's `SeenItemKey.For` computes it.
- Strings: `name` is 1 to 39 characters. `description`, a stat's `name`, `kind` and `rankName`, and the entries of `effects`, `otherLines`, `canBe` and `blessings` are at most 500. None of these strings holds control, format, private-use, surrogate or unassigned characters.
- Lists: `stats`, `effects` and `otherLines` have at most 64 entries, `canBe` at most 6, `blessings` at most 5.
- Fixed values: a stat `kind` is one of `Plain`, `Percent`, `Soulstone`, `Regen`, `Duration`, `Single`, `Rank`. `canBe` values are from `CanWhetstone`, `CanSoulstone`, `CannotSoulstone`, `CanEnchant`, `CannotEnchant`, `CanOsiris`, in that order with no duplicates. `blessings` values are from `Gorn`, `Kwai`, `Osiris`, `Purple One`, `Skua`, in that order with no duplicates.
- Shape: with `statsKnown` true there is at least one stat. With `statsKnown` false (a placeholder) `description` is empty, `stats`, `effects`, `otherLines` and `canBe` are empty, and there is at least one blessing.
- Times: `firstSeen` is not after `lastSeen`, neither is more than 5 minutes in the future or before 2000-01-01.
- `sprite` is null or in `[0, SpriteMaxExclusive)`.

```json
{ "accepted": 1, "rejected": [ { "key": "bc7e3197...", "reason": "too long: description" } ], "receivedAt": "2026-12-06T18:00:00.123456+00:00" }
```

A rejection's `key` is the record's uploaded `key` when that is 64 lowercase hex characters, and `null` otherwise. A record that doesn't fit the format's JSON types is rejected as `malformed`.

Status codes: `200`, `400` (bad JSON, bad gzip, `version` not 1, `data.items` not an array, all as `{"error":"..."}`), `404` (unknown server), `413` (body or record count over the limit, as `{"error":"..."}`), `429` (rate limit: 30 uploads per IP per 10 minutes by default).

### `GET /v1/servers/{serverId}/items`

Searches, with the same filtering and sorting as the in-game Items page. One row per item name. Filters and sorts look at each name's head version only (the latest version with stats). Stat names are case-sensitive and must be known (otherwise `400`), and bounds are integers. When sorting by a stat, items without it come last in both directions, with ties broken by name.

| Parameter | Meaning |
|---|---|
| `q` | Case-insensitive substring of the name, at most 100 characters. |
| `stat` | Repeatable, at most 16. `Name`, `Name:min`, `Name::max` or `Name:min:max`. The item must have the stat with `passive` inside the inclusive bounds. |
| `enchantable`, `soulstoneable` | `true` or `false`. |
| `sort` | `Name` (default), `Last seen`, `First seen` or a stat name. |
| `order` | `asc` (default) or `desc`. |
| `page` | From 1. Default 1. |
| `pageSize` | 1 to 200. Default 100. |

`GET /v1/servers/tlg.abyss.codes_5555/items?q=pick&stat=Weapon%20Value:5&sort=Name`

```json
{ "rows": [ { "name": "Pick-Axe", "moreVersions": false, "versions": [ { "key": "bc7e3197...", "name": "Pick-Axe", "...": "..." } ] } ],
  "page": 1, "pageSize": 100, "total": 1 }
```

`versions` holds at most 50 versions: those with stats first, then newest. `moreVersions` is true when there are more. Every version carries the name's blessings. Status codes: `200`, `400` (`{"error": "..."}` naming the bad parameter), `404`.

### `GET /v1/servers/{serverId}/items/{key}`

One record by its 64-character lowercase hex key. `200` with the record, or `404`.

### `GET /v1/servers/{serverId}/items/by-name/{name}`

The row for one exact name. `200` with `{ "name", "moreVersions", "versions": [...] }` as above, or `404`.

## Deploying on Dokploy

1. **Database.** In the project, create a PostgreSQL database (version 17). Note its internal connection URL.
2. **Application.** Create an application from this repo with build type **Dockerfile** (path `Dockerfile`). Turn on **Enable Submodules** for its Git source: the build needs `external/thelastgate-godot`, and fails with a clear message if it's empty. Only Core's source is copied into the build, so the client's art and data never are.
3. **Environment.**
   ```
   ConnectionStrings__Catalogue=postgresql://USER:PASSWORD@DB-APP-NAME:5432/DATABASE
   Proxy__KnownNetworks__0=10.0.0.0/8
   ```
   The connection string can be the database's internal URL as Dokploy shows it, or the `Host=...;Password=...` form. Set `Proxy__KnownNetworks__0` to the subnet of `dokploy-network` (`docker network inspect dokploy-network`); `10.0.0.0/8` covers Swarm's default overlay range.
4. **Domain.** Add a domain with container port **8080** and HTTPS on. Traefik terminates TLS and forwards to the app.
5. **Health check.** `GET /health` answers `200 {"status":"ok"}` once the database is reachable. Migrations run on every start and are safe to repeat.

Traefik sets `X-Forwarded-For` to the real client and drops any value the client sent. The service trusts that header only from loopback, `Proxy:KnownProxies` and `Proxy:KnownNetworks`, so each player gets their own rate limit. Don't publish port 8080 on the host: with the port reachable only through Traefik, nothing else can claim to be the proxy. If every player shares one limit after deploying, check the address Traefik connects from against `Proxy:KnownNetworks`.

### With Caddy in front of Dokploy

When Caddy is the public entry point and terminates HTTPS, set the Dokploy domain to **HTTP** (HTTPS off) with container port 8080. Traefik then replaces `X-Forwarded-For` with Caddy's address, so Caddy passes the player in a header of its own:

```caddyfile
api.example.com {
	request_body {
		max_size 6MB
	}
	reverse_proxy TRAEFIK-HOST:80 {
		header_up X-Client-IP {remote_host}
	}
}
```

and the application gets one more variable:

```
Proxy__ClientHeader=X-Client-IP
```

`header_up` replaces any `X-Client-IP` a client sent, so players can't choose their own address. That holds only while Traefik is reachable through Caddy alone: don't expose Traefik's ports 80 and 443 to the internet, or anyone could skip Caddy and set the header themselves.

Leave Caddy's and Traefik's access logs off, or keep client addresses out of them, so the privacy rule below still holds.

## Privacy

No uploader identity is stored or logged: no IP, user agent, account, character or upload ID. Request bodies are never logged. An IP lives only in the rate limiter's memory.

## Client obligations

The catalogue is written by anyone, so the service validates every record and serves only plain, bounded data. Clients must still:

- Treat every response as untrusted. Run each received record through the same checks the service applies to uploads, and drop any that fail.
- Show item text as plain text only. No BBCode, markup or rich text for API data.
- Bounds-check `sprite` before using it, and cap how much is read from a response.
- Use the data only for display. Never let it drive commands or file paths, or write into the player's own seen-items log.

## Updating Core

Core lives in `external/thelastgate-godot`. Changes to it are made in the client repository. To pick them up, move the submodule to the new commit, run `dotnet test`, and commit the changed submodule pointer:

```sh
git -C external/thelastgate-godot fetch
git -C external/thelastgate-godot checkout <commit>
git add external/thelastgate-godot
```
