# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this repo is

Oathbound (internal name `Oathbound.Plugin`) is a consent-based Owner/Sub control plugin for FINAL FANTASY
XIV, built on Dalamud. Ongoing commands (title/outfit/gesture/follow/moodles/restraints) and every peer notice
travel between the Owner's and Sub's own clients over a live, end-to-end encrypted connection to the Cloudflare
Worker relay (`worker/`), never as game chat - nothing crosses the wire but short alias words sealed for the
pairing, and everything is applied locally by the Sub's own Glamourer/Penumbra/Honorific/Moodles IPC calls. See
`README.md` for the full feature/consent-model writeup and `ffxiv-collar-system-design.md` for the original
feasibility research.

The relay also handles pairing, recovery backups, encrypted catalog sync and encrypted rulebooks - see
Architecture below. Pairing is by code only (`Oathbound.Plugin/Relay/CodePairingService.cs`, no tells,
asynchronous, both people confirm each other's character); a client refuses to pair with a version from before live
messaging. README is user-facing and light on pairing internals - read the code (and the local openspec specs
`collar/pairing`, `collar/pairing-recovery`, `collar/relay-messaging`, if present) for the current behavior.

This is two independently built and independently deployed things sharing one repo:
- `Oathbound.Plugin/` - the Dalamud plugin (C#/.NET), shipped as a GitHub Release + `repo.json` third-party
  Dalamud feed.
- `worker/` - the Cloudflare Worker relay (TypeScript), deployed directly via `wrangler deploy`, not tied to
  plugin releases at all.
- `protocol/` - the wire-format source of truth both sides must agree with byte-for-byte (see below).
- `openspec/` - OpenSpec (`schema: spec-driven`) planning, **gitignored and kept local only** (never
  committed). Capability specs live under `openspec/specs/collar/*`, in-flight work under `openspec/changes/`.
  Use the `opsx:*` skills/commands for that workflow rather than hand-editing those directories.

## Commands

### Plugin (Oathbound.Plugin)

```
dotnet build Oathbound.slnx                                          # build everything
dotnet build Oathbound.Plugin/Oathbound.Plugin.csproj                # build just the plugin
```

Requires a .NET 10 SDK and Dalamud installed at least once (`DALAMUD_HOME` env var if it's not at the
default `~/.xlcore/dalamud/Hooks/dev` / XIVLauncher path). The csproj forces `Platform=x64` unconditionally,
so build output always lands in `bin/x64/Debug/` (or `Release/`) regardless of how you invoke the build.

There is no automated test project for the plugin - correctness on the C# side is verified by building and
by manual in-game testing (see `README.md`'s "Activating in-game" section), not by an automated suite.
`protocol/vectors/crypto-vectors.json` is exercised only from `worker/test/` now.

### Worker (worker/)

```
cd worker
npm run dev                 # wrangler dev --env local
npm run lint                # eslint . --max-warnings 0
npm run typecheck           # tsc --noEmit
npm test                    # vitest run (Workers pool + miniflare, env.local, D1 migrations auto-applied)
npm run test:watch
npx vitest run path/to/file.spec.ts        # single test file
npx vitest run -t "test name"              # single test by name
npm run db:migrate:local                   # wrangler d1 migrations apply RELAY_DB --local --env local
npm run db:migrate:staging                 # --remote --env staging
npm run deploy:staging                     # wrangler deploy --env staging
npm run deploy:production                  # wrangler deploy --env production
```

Tests run against `wrangler.toml`'s `env.local` (in-memory D1/R2 via miniflare), not staging/production.
`worker/wrangler.toml`'s base block has no bindings and is never deployed directly - always target an
explicit `--env`. `testing` is an isolated relay for trying changes without touching staging (own worker, D1, R2). Plugin builds reach
it only with `dotnet build -p:RelayTesting=true` (local builds). Released builds, `-testing` tags included, always use
staging, so a testing release that needs worker changes needs them deployed to `--env staging` first.
`staging` is the environment the shipped plugin actually talks to
(`RelayClient.RelayOrigin` in the plugin is hardcoded to `oathbound-relay-staging...workers.dev`);
`production`'s D1 database ID is still the literal placeholder `REPLACE_WITH_PRODUCTION_D1_ID` and isn't
deployable as-is.

Live-monitoring the deployed worker: `npx wrangler tail --env staging` (or the Cloudflare dashboard's Workers
& Pages -> `oathbound-relay-staging` -> Logs tab). Observability (`[env.X.observability]` in `wrangler.toml`)
is enabled with full log sampling on all three environments.

### Releasing the plugin

A version bump commit is not a release by itself - nothing ships until the matching git tag is pushed:

1. Bump `<Version>` in `Oathbound.Plugin/Oathbound.Plugin.csproj` and replace the release notes in
   `UI/Windows/Changelog.cs` (it holds only the current release's notes - replace `Latest`, don't add to it; the What's
   new window opens once per update, only when `Latest` is for that version),
   set `repo.json`'s `Changelog` (plain text, shown in Dalamud's Plugin Installer) to the same notes,
   then commit as `release: X.Y.Z <description>`.
2. `git push origin master`
3. `git tag vX.Y.Z && git push origin vX.Y.Z`

Pull first: the release bot's `chore: point repo.json at ...` commit usually lands on `master` after every
release, so local `master` is typically one commit behind. Never push or tag unless asked.

The tag push triggers `.github/workflows/release.yml`, which builds the plugin, publishes a GitHub Release
with `latest.zip`, then checks out `master` again and auto-commits `chore: point repo.json at vX.Y.Z`
(`stefanzweifel/git-auto-commit-action` - its commits show the triggering user as `Author` but
`github-actions[bot]` as `Committer`, which is normal, not a manual edit). `repo.json` is what Dalamud's
Plugin Installer actually polls (via `raw.githubusercontent.com`, ~5 min CDN cache) - a correctly-updated
`repo.json` does not mean testers see the update immediately, since Dalamud only refetches third-party repos
on launch or manual refresh (`/xlplugins` -> reopen/refresh, or restart the game).

`.github/workflows/pr-build.yml` only builds `Oathbound.Plugin/Oathbound.Plugin.csproj` on PRs to `master` -
it does not run the worker's tests/lint.

The worker (`worker/`) is never touched by either workflow and never needs a plugin version bump or tag -
deploy it directly with `npm run deploy:staging` / `deploy:production`.

## Architecture

### Plugin layout

```
Oathbound.Plugin/
  Ipc/          thin wrappers around Glamourer.Api, Penumbra.Api, Honorific's IPC, Moodles' IPC, vnavmesh, ...
  Commands/
    Chat/         the chat listener, trigger composer/sender, gag rewrite, command describer/selector
    Categories/   one handler per command category (title, outfit, gesture, moodles, collar, toys, ...)
    Restraints/   restraint command, locks, keys, struggle
    Movement/     movement lock hooks, walk-only, action blocking
    Leash/        follow/leash, mounts, area travel, leash-off notice
    Teleport/  Cage/  Catalog/  Options/ (shared command options)  Owner/ (Owner-side trackers)
  Config/       persisted plugin configuration, including the Sub's alias definitions and device identity
  UI/
    Windows/      CollarWindow (main), SettingsWindow, SubControlWindow, Favorites, pickers, Quick Access
    Modules/      ModuleWindow, one partial per module, plus module helpers
    Views/        panels embedded in windows (pairing, recovery, status views, header pieces)
    Widgets/      shared ImGui building blocks (Card, Section, Layout, Theme, Status, SendButton, ConfirmDelete,
                  TimeText, ListDetail, NavBar, ...)
    World/        drawing in the game world (leash, cuffs, cage bounds, status icons)
    Tutorial/     guided tours
    Owner/        the Owner's view of relay-reported collar and cage status
  Safety/       panic handler and in-memory "what's currently applied" state
  Relay/        everything that talks to the Cloudflare relay (see below)
  Rulebook/     rulebooks, oaths, decks and the ledger
  Games/        games between the two people of a pairing
  Achievements/ private, local achievements: the catalog, counters and unlocks (never sent anywhere)
```

New status text goes through `Status` (its kinds have fixed colours), every Owner send through `SendButton`/`SendGate`,
every saved-item delete through `ConfirmDelete`, and every shown time through `TimeText`.

Subfolders are for finding things only: every file in `Commands/` is in namespace `Oathbound.Plugin.Commands` and every
file in `UI/` in `Oathbound.Plugin.UI`, whatever subfolder it sits in. New files follow the same rule.

Owner and Sub share one codebase, one window, and one build - there is no separate Owner/Sub project, and
Role only changes what a client does with incoming commands and what it declares during pairing.

### The relay

`Oathbound.Plugin/Relay/` <-> `worker/` carries everything between two paired clients.

- **Live messaging** (`collar/relay-messaging`): each install keeps one WebSocket (`RelaySocket.cs`) to its own
  `DeviceHub` Durable Object (`worker/src/hub/`, one per device key id, hibernation API so idle connections cost
  nothing). Durable Object awake time is what's billed (the account shares 400k GB-s a month with PoseKit's relay and
  bills overage in whole $12.50 units), so nothing may wake an idle hub. Keep-alive is the text `ping` every 30 s,
  auto-answered `pong` without waking. Never use .NET's `KeepAliveInterval`. No pong within 20 s means a dead socket.
  The hub sets no alarm per connection: a late auth is refused, and stale pending sockets are swept when the hub runs
  anyway. The hub sends a challenge the client signs with its device key (`socketAuth` in `protocol/`), then
  forwards `send` frames to the other member's hub after checking pair membership and side, holds a frame up to
  120s for a peer that just dropped, and acks `delivered|held|offline|needs_update|over_limit|over_budget|refused`.
  Frames are sealed by `PeerMessageCrypto` with a key from static ECDH between the two device keys; the AAD binds
  pair, epoch, sender side, seq and send time. `PeerMessenger` is the only send/receive API: it rejects frames
  claiming our own side (reflection), seq at or below `LastAcceptedFrameSeq` (replay) and frames older than 120s.
  Worker routes that change pair state call `notifyPeer` (`lib/hints.ts`), so the other member's client runs its
  pair status check at once; the 30-minute check stays as the offline backstop.
- **Chat** rides the same socket as a `channel: "chat"` frame with its own key label, seq counter and no 120s age
  limit: the recipient's hub stores it in `chat_mailbox` (7 days, 200 per sender per pair) and sends receipts back,
  kept in the sender's `chat_receipts` if it's offline. A device only gets chat after declaring `features: ["chat"]`
  at auth. Chat has its own rate limit and `globalDailyChat` budget. Plugin side: `ChatService` (gag rewrite, toasts,
  unread) over `ChatHistoryStore` (one local file per partner under `chat/`) and `ChatWindow`; a message is only ever
  shown, never run. A picture is a `kind: "image"` chat message carrying an id and a one-off key: `ChatImageService`
  shrinks it, encrypts it (`ChatImageCrypto`) and uploads the blob to `/v1/chat-images/upload` (R2 + `chat_images`,
  7 days, either pair member; the cron drops expired and revoked ones), and the receiver fetches and caches it under
  `chat/images/`.

- **`CodePairingService.cs`** is the default pairing flow: a pairing code (`PairingCodes.cs`, 80-bit Crockford
  base32) derives both the invitation's lookup id and the AES key for each side's character name/world, so the
  relay never sees who pairs. The inviter confirms the accepting character before consume; the character blob's
  `transport` marks a live-messaging client, and either side refuses one without it. **`BackupService.cs`** keeps an encrypted backup of the device key + pairings on the
  relay under a recovery code, and **`RevocationService.CheckPairStatusAsync`** ends any pairing whose relay pair
  row (a permanent tombstone) is revoked - that's how unpair reaches an offline peer.
- **`PairingService.cs`** activates (`ActivateLocally`, only after the relay's pair row matches both verified device
  keys) and tears down pairings; unpair publishes a revocation, which reaches an online peer through its hint.
- **`RelayClient.cs`** is the one HTTP boundary to the Worker (`RelayOrigin` is release-pinned to
  `oathbound-relay-staging...workers.dev`, not user-configurable). Every mutating call is signed with the
  device's own ECDSA key (`x-relay-device-key-id`/`-timestamp`/`-nonce`/`-signature` headers); reads are
  capability-only (the id in the URL path is itself the proof of possession).
- **`DeviceIdentityService.cs`** generates/persists each install's ECDSA P-256 device identity (DPAPI-
  protected on Windows, best-effort plaintext fallback otherwise - explicitly documented as *not* a real
  confidentiality guarantee under Wine).
- **`RelayCrypto.cs`** deliberately uses BouncyCastle, not `System.Security.Cryptography`, for EC key
  generation/signing: Wine's CNG shim doesn't implement EC key generation, which would crash the plugin on
  load under Wine if it used the BCL's CNG-backed `ECDsa`. AES-GCM/SHA-256 stay on the BCL since those aren't
  CNG-backed and aren't affected.
- **`CanonicalJson.cs` / `EnvelopeCanonical.cs`** implement the RFC 8785 (JCS) subset the protocol needs.
  This must byte-for-byte match the Worker's `canonicalize` npm package output for every envelope shape, or
  every signature verification on one side or the other silently fails - `protocol/vectors/crypto-vectors.json`
  is the cross-runtime source of truth this is tested against (see `worker/test/vectors.spec.ts`); there is
  no automated check on the plugin side, so a change here needs manual in-game verification against a
  running relay.

### protocol/

Shared, language-agnostic definition of the relay wire format: `constants.json` (timestamp tolerance,
expiry/size limits, request-signing shape), `schemas/*.schema.json`, and `vectors/*.json` (cross-runtime
crypto/canonicalization test vectors). Both `Oathbound.Plugin/Relay/` and `worker/src/` are hand-written
implementations of this contract in two different languages - when changing anything about envelope shape,
signing, or canonicalization, `protocol/` is the thing to update first; `worker/test/` enforces agreement
on the Worker side, but the plugin side has no automated check and needs manual verification instead.

### worker/ (the Cloudflare Worker relay)

```
worker/src/
  index.ts        routing
  routes/         invitations.ts (create/fetch/accept/consume), pairs.ts, revocations.ts, catalog.ts,
                  mailbox.ts (automatic catalog push/pickup), backups.ts (recovery backups), health.ts,
                  socket.ts (hands the WebSocket upgrade to the device's hub)
  hub/            DeviceHub Durable Object (live connection, challenge auth, frame forwarding, held frames, hints)
  lib/auth.ts     verifySignedRequest - the one place every signed request's headers+signature are checked
  lib/quotas.ts   per-device/per-pair/global rate limits, the daily work/safety/live budgets (chargeLive) and the
                  circuit breaker (assertCircuitBreakerClosed)
  lib/hints.ts    notifyPeer - pushes a pair hint to the other member's hub after a state change
  lib/pairs.ts, crypto.ts, capability.ts, deviceKeys.ts, log.ts, ...
```

Storage is Cloudflare D1 (`RELAY_DB`, migrations in `worker/migrations/`) for invitations/pairs/revocations/
nonces/quota counters, R2 (`RELAY_CATALOG_BUCKET`) for encrypted catalog-sync ciphertext, and each `DeviceHub`'s own
SQLite for a short pair cache and held frames (needs Workers Paid; budgets in `lib/quotas.ts` are sized to its
included usage by `scripts/capacity-model.mjs`). The relay never
sees plaintext catalog contents or character identity - see `lib/log.ts`'s `FORBIDDEN_FIELD_NAME_PATTERN`,
which throws if a log call site ever tries to emit a field name that looks like it could carry secrets,
signatures, ciphertext, or character/world identity.

`verifySignedRequest` (`lib/auth.ts`) is the single chokepoint every mutating endpoint runs through: header
shape, a `TIMESTAMP_TOLERANCE_SECONDS`-bounded clock check (300s, from `protocol/constants.json`), a resolved
public key (either from the request body itself for first-contact operations like invitation creation, or
from a previously-remembered device key for operations that require prior proof), a device-key-id/public-key
match, ECDSA signature verification, and nonce-replay rejection - every failure path throws the same generic
`"unauthorized"` `RelayError` so a caller can never distinguish *which* check failed.

### Consent/safety model

Everything gameplay-facing is designed so nothing can ever apply to a Sub's character without that Sub's own
plugin, pairing, and per-category permission all being true at the moment a command frame arrives - see README.md's
"Consent model" and "Automation risk / ToS disclosure" sections for the full model (panic-as-safeword, scoped
revocable permissions, Gagged/Chat-action being called out as materially riskier automation surfaces). That
model is a constraint on any new feature here, not just documentation.

Everything the plugin sends on its own must be listed in README's automation section. Today that is, all as relay
notices: the Owner's `leash travel` on area change (`LeashTravelWatcher`), the Sub's `collarleash off <reason>`
notice when a leash ends on its side, its `collarleash paused <code>` / `collarleash tpfail <code>` notices when a
leash trip or an Owner's Teleport doesn't reach the Owner (`LeashOffNotifier`), the Sub's `collarleash on` notice and
an Owner-written `collarsay` message from an accepted presence rule (`RulebookService.PresenceExtras`), the Sub's
`collarstruggle free <restraint>` / `collarstruggle key <restraint>` notices (`RestraintCommand.StruggledFree` /
`KeyUnlocked`), the `collargame` piece report (`stripped`) and game-ended (`quit`) notices during a game
(`GamesService`), and the Sub's generic `collarsafeword panic <at>` safety notice to each Owner on panic
(`SafewordNotifier`, always on, at most once a minute), the Sub's `collarreceipt` apply receipts for each Owner command
frame that asks for one (`CommandReceiptSender`: applied or refused plus one fixed reason code, coalesced to about one
frame a second, always on, never for rulebook consequences), plus notices tied to a user action (the Sub's
`collardecision` rulebook/oath Accept or Decline with an optional decline reason, from `RulebookService`; Grant leave).
New clients never send a catalog request notice; they answer an older Owner's request only by republishing the catalog
to the mailbox. Accepted rulebooks (`Rulebook/`) run consequences on their own, but only through
`ChatCommandListener.RunRulebookCommand` and `ConsequenceQueue`, limited to `ConsequenceValidator`'s categories (never
chat, teleport, leash or collar) - except a presence rule's leash/unleash and message to the Owner, which run outside
the queue's commands but behind its cooldown and the Sub's Follow permission.

Game chat the plugin sends: `ChatSender` (the Games Roll button's `/random <n>`, `/dice <n>` and a bare `/p`, and the
click-only "Ask them to update" tell to a partner on a version without live messaging), a user-configured Reactions
chat reply, a Custom Trigger chat action, and Gagged's rewrite of the Sub's own lines. Nothing between paired players
goes through chat. Commands and notices are composed in `CommandComposer` and dispatched by `ChatCommandListener`
from frames `PeerMessenger` accepted; notice handlers check the pairing's direction and fail closed.
`LegacyTellDetector` only recognizes tells in the old format from a paired partner's confirmed character, hides
them, marks the pairing `NeedsUpdate` and explains once - it never applies them.

A pairing is between two people, each with one or more characters. `PairingState.PeerCharacters` holds the
peer's characters, and identity checks go through `PairingState.IsConfirmedCharacter` / `PluginConfig.FindPairing`,
never `PeerName`. `PeerName`/`PeerWorld` is only the peer's current character (`PairingState.ResolveTarget`: the
fresher of the peer's published presence and the confirmed character its last accepted frame named, then the first
confirmed character), used for labels and finding them in the world. Every command frame names the Owner's
character; an Owner's new character stays `Pending` (commands sent from it are refused) until the Sub confirms it; a
Sub's are confirmed automatically.
`CharacterRecordService` publishes this install's `MyCharacters` (plus the current one, and the Sub's confirmations)
as an end-to-end-encrypted record on each pair row (`POST /v1/pairs/:id/characters`) and applies the peer's record
from the pair status check. Plugin state stays per install, so everything applied to a Sub follows them to every
character.

The Owner never sees the Sub's real state: `OwnerStatusEstimateTracker` builds an estimate from the commands the
relay reported delivered and the Sub's client didn't refuse - `OwnerReceiptTracker` turns delivery plus the Sub's apply
receipt into one `CommandOutcome` (applied / refused / not confirmed after 15 s / legacy for a Sub whose character record
doesn't declare `receipts`), which the feedback line, estimate, toy status and cage store follow. Four pieces of real state flow back: the leash-off notice, and the collar status, cage status and safeword the
Sub's `CollarStatusReporter` / `CageStatusReporter` / `SafewordNotifier` post to the relay (the safeword is always
reported, and only says that it happened) (read by the Owner into `OwnerCollarStatusStore` /
`OwnerCageStatusStore` during the pair status check). Separately, with SimpleHeels installed, `SharedStatusPublisher`
puts the Sub's gagged/restrained/leashed flags, leash length and a hashed Owner name on an `oathbound` SimpleHeels tag
that sync services carry to synced players; `SharedStatusReader` reads it from nearby players into
`StatusIndicatorState` for unpaired characters only. It's visual only, always on, and cleared on panic/unpair/unload. Panic (`PanicHandler`) reverts everything
local except a locked collar - the collar only comes off via the owning Owner's `collar unlock` or unpairing.

A cage (`CageService`) closes the Sub's own escapes while it holds them; every Sub-side escape (permission toggles,
struggle, keys, Take off, stopping a toy/animation, rulebook accept/decline) checks
`CageService.IsCaged`. Panic and unpairing must always open it - never add a cage check to either.

Games (`Games/`) are the one two-way feature: both clients run the same rules from roll lines they read themselves
plus `collargame` notices for moves a roll can't show, and a loss only ever acts on the local player (`StripService`'s
`game:` holder in `SlotLockManager`, which skips locked slots but strips over an unlocked outfit). Panic ends a game first. A party roll sends a bare `/p` first, since `/dice` rolls where chat is.

Guided tours live in `UI/TutorialCatalog.cs` and point at sections by their `Section.Begin` id. Renaming,
removing or adding a module section needs the matching tour step updated there.

## Code comments

Keep comments minimal: only the non-obvious *why* (workarounds, threading, wire-format/security invariants).
No spec/design references (`collar/...`, `design D4`), no change history, nothing that restates the code.
