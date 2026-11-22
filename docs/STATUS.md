# Dead Drop: status and where to continue

**Last updated:** 22 Nov 2026, end of session 1. Keep this file current at the end of every work session.
**Handing over to another agent?** Give it `docs/HANDOFF_PROMPT.md`.

## Where we are

| Phase | State |
|---|---|
| 0. Risk spikes | ✅ All 6 passed. Spikes 4 and 5 passed in the Android emulator (MWA connect + sign; 1 approval → 50/50 session-signed inputs). **One real phone / Seeker check still owed** |
| 1. Programs | ✅ Done. Both programs on devnet; 8 raids run (7 settled end to end, 1 empty lobby cancelled) |
| 2. Unity client | 🟡 **Next.** URP 3D project exists, with chain code for join / session / input. No game scene yet |
| 3. Game feel | ⏳ Not started |
| 4. Bots, private lobbies, spectating | 🟡 Bots exist as TS scripts (`tools/bots`), not in Unity. Private lobbies work onchain (raid #4) |
| 5. Demo + submission | ⏳ Not started |

## Decisions that change the PRD (all in `docs/decisions.md`)

- **D4 One rollup:** the whole raid runs on the **Private Ephemeral Rollup (TEE)**, with read permissions per account. Bags, pouches and crate contents are private; the rest is public.
- **D12 3D:** Unity URP **3D**, **third-person camera like Free Fire**, **stylised semi-realistic** art from free licensed packs only. The onchain game stays a flat 64×64 m floor, unchanged.
- **D10 Storm:** each shrink moves toward one of the open exits.
- **D11 Collector:** it only catches after its 2 s lock-on warning. Speed tuning waits for human playtests.
- **D6 Latency:** the KPI is split into rollup time (met) and network round trip (~80–150 ms to Singapore).
- **Unity:** 6000.3.29f1 (6.3 LTS). Solana Unity SDK pinned to `main` @ `bd0d30f` (1.3.0, includes MWA v2).

## Next steps, in order

1. **Phase 2: Unity client (grey boxes first).**
   1. Generate the 3D Warehouse scene from `client/Assets/DeadDrop/Data/warehouse.json`: 3 m walls, doors, crate spots, exits (editor script, reproducible).
   2. Third-person character controller + Cinemachine camera. Left stick moves (past 80% = sprint), right side aims and fires. 5° aim assist.
   3. **RaidNet:** send `input` at 20 Hz signed by the session key. Use account **subscriptions** (not polling) on the Private ER for the raid + all PlayerStates.
   4. **Netcode (PRD):** predict your own movement, show others 100 ms behind (interpolate the last two snapshots), reconcile when off by more than 0.3 m.
   5. Lobby flow: Play → Free Play lobby → one wallet approval (session + join) → raid.
   6. **Milestone:** two clients (two emulators, or emulator + WebGL) moving on one map through the rollup.
2. Real phone / Seeker check of the APK + wallet.
3. Phase 2 continued: shooting (`fire`), crates (`start_open` / `finish_open`), extraction, storm, Collector visuals, HUD, minimap.
4. Phase 3 feel, Phase 4 bots in Unity / private lobby UI / spectator, Phase 5 README + demo.

## What exists and where

### Onchain (devnet only)
| Thing | Address / path |
|---|---|
| Game program | `EjcVLx5o2pDQVEmjhXnZoGvgsXTJcQcsntXy8KQmHCPi` (`programs/dead_drop_game`) |
| Vault program | `GHoNCjGn2vz6DxcB4UAFJi1NgoV8ovPZDvf26gtwvpiC` (`programs/dead_drop_vault`) |
| Config PDA | `Dk7oYsMaKcvfTRc7pSV7Sc99GVJkVCxjUqCCydb3L7S9` (PRD default rules, `raidsCreated` = 8) |
| Vault state / test token mint | `7JW2HifK…` / `CHpF6UpGtznbBF3xVhmYDJ7SUuKH3jBGjv8KVKAAG4x7` (faucet: 1,000 tokens per 60 s) |
| Free Play reserve | ~1,400 test tokens left (100 per raid + rollover) |
| Private ER (TEE) | `https://devnet-tee.magicblock.app`, validator `MTEWGuqxUpYZGFJQcp8tLN7x5v9BSeoFHYWQQ3n3xzo` |
| Deploy / payer wallet | `~/.config/solana/civitas-deployer.json` (`Pga9oB2E…`), ~8.34 devnet SOL. Upgrade authority for both programs |
| Raids on devnet | #0–#5, #7 settled; #6 cancelled. Records in `docs/raids/` |

### Code
- `programs/dead_drop_game/src/sim.rs`: every game rule as pure functions (the tests drive these). `lib.rs`: instructions. `contexts.rs`: accounts. `state.rs`: `Rules` (all tunables) + accounts. `map_data.rs`: generated.
- `programs/dead_drop_game/tests/`: `rules.rs` (17 tests), `property_loot.rs` (10,000 raids), `debug_raid.rs` (ignored tracer).
- `programs/dead_drop_vault/src/lib.rs`: money (377 lines).
- `tools/sdk/index.ts`: TypeScript client for the whole lifecycle (lobby → VRF → delegate → private setup → crank → end → settle).
- `tools/keeper/`: `setup.ts` (one-time), `raid.ts` (full raid with players + bots), `spike5.ts` (lobby for the Unity app; `--resume <id>`), `raids.ts` (list raids), `cancel.ts`, `status.ts`, `check_offsets.ts`.
- `tools/bots/brain.ts`: Free Play bot brain (same navigation graph as the Collector).
- `tools/mapgen/gen.ts`: the Warehouse map → Rust constants + Unity JSON + `docs/map.txt`.
- `client/` (Unity 6.3 LTS, URP 3D):
  - `Assets/DeadDrop/Editor/DeadDropBuild.cs`: `Setup()` (SDK sample, TMP essentials, Input System only, Android player settings, Gradle template), `BuildAndroidCli`, `BuildWebGLCli`, `BuildSpike5Cli`, `CreateSpike5Scene`.
  - `Assets/DeadDrop/Scripts/Chain/DeadDropChain.cs`: program IDs, PDAs, verified raw byte offsets, builders for `join_raid`, `input`, `create_session_v2`.
  - `Assets/DeadDrop/Scripts/Chain/TeeAuth.cs`: Private ER auth token signed by the session key.
  - `Assets/DeadDrop/Spikes/Spike5.cs`: the working one-approval + session-input flow (reference for RaidNet).
  - `Assets/DeadDrop/Data/warehouse.json`: map, doors, crate spots, exits, spawns, waypoints, nav tables.

### Docs
- `docs/prd.md`, `docs/whitepaper.md`: specs (from your PDFs). `docs/map.txt`: the map in ASCII.
- `docs/spikes.md`: Phase 0 results with numbers. `docs/img/`: spike screenshots.
- `docs/decisions.md`: every decision and why (D1–D12).
- `docs/architecture.md`: how the pieces fit, accounts and visibility.
- `docs/raids/raid-*.json`: devnet raid records.
- `docs/HANDOFF_PROMPT.md`: prompt for another AI agent to continue.

## How to build and run

```bash
# programs: use Anchor CLI 1.0.2 (the Homebrew `anchor` 0.32.1 misreports program IDs)
~/.avm/bin/anchor-1.0.2 build --ignore-keys
cd programs/dead_drop_game && cargo test --release          # rules + 10,000-raid property test (~35 s)
# deploy an upgrade (needs ~4.4 SOL buffer; run `solana program extend <id> 20000` first if the .so grew)
solana program deploy target/deploy/dead_drop_game.so --program-id target/deploy/dead_drop_game-keypair.json --url devnet
# after an upgrade, wait ~2 min before using it on the Private ER (it caches the old binary)

# devnet raids (from tools/)
npx tsx keeper/raid.ts --players 2 --bots 2                  # full Free Play raid
npx tsx keeper/raid.ts --players 2 --bots 0 --peaceful --private-no-collector --fee 10   # shows payouts
npx tsx keeper/raids.ts                                      # list raids

# Unity (CLI: ~/.unity/bin/unity; add it to PATH)
unity open client && unity status --until-ready --project-path client
unity command script eval --code 'DeadDrop.EditorTools.DeadDropBuild.Setup();' --timeout 600 --project-path client
unity command script eval --code 'DeadDrop.EditorTools.DeadDropBuild.BuildAndroidCli();' --timeout 3000 --project-path client
unity command console status --project-path client          # compile / console errors

# Android emulator
~/Library/Android/sdk/emulator/emulator -avd DeadDrop_Pixel &
~/Library/Android/sdk/platform-tools/adb install -r client/Builds/Android/DeadDrop.apk
```

## Key numbers measured

- Rollup throughput: 8 clients × 20 inputs/s = 158 tx/s, 0 lost (regular and private rollup).
- Input → state visible (Mac → Singapore): p50 80 ms, p90 ~150 ms. Network round trip; the rollup adds ~0–5 ms.
- Crank tick: 19.84–20.11 Hz on devnet. VRF inside the private rollup: 349 ms.
- One wallet approval per raid (TS and Unity). Raid end → payout: 7–11 s.
- Unity on emulator: session-signed inputs 50/50; confirm p50 195 ms / p90 294 ms (polling; subscriptions will be faster).
- Android APK (SDK wallet sample): 55 MB. First IL2CPP build ~7 min, then ~1–2 min.

## Gotchas learned the hard way

- **Builds:** use Anchor CLI 1.0.2. `cargo build-sbf` with platform-tools v1.54 makes binaries that crash on devnet.
- **VRF:** `program_identity_pubkey` and the `#[vrf_callback]` identity must be compile-time `const`s, or you run out of compute. Declare `slot_hashes` yourself.
- **ephemeral-rollups-sdk 0.20.0:** its `crank` feature doesn't compile; we build `ScheduleTask` by hand.
- **Private ER timing:** write to freshly delegated accounts only after ~3 s (the SDK retries). After a program upgrade, the rollup runs the old binary for ~2 min.
- **Unity SDK:** `SessionWallet` makes **V1** tokens; we need **V2** (built in C#). Solana.Unity `PartialSign` drops empty signature slots; fill slot 0 with zeros before the wallet signs.
- **Unity Android:** Input System only ("Both" pops a blocking dialog). TMP essentials must be imported. Unity dialogs are invisible to agents: ask the user if a build stalls.
- **`unity close` with an unsaved Untitled scene** won't quit. Use `--force` only when nothing needs saving.
- **Git:** `client/Library`, `client/.utmp`, `client/Builds`, `client/Assets/Samples` are ignored. Never commit keys (`.keys/`, `*keypair*.json`).

## Open issues

- The Collector caught every target in Free Play test raids. Warning fixed; tuning needs human playtests.
- Free Play TS bots are crude (they shoot whoever is near).
- Real Seeker / Android phone check needed (the emulator can't do Seed Vault). The app needs its own MWA identity URI + Digital Asset Links before the Seeker build (sample shows "Verification failed").
- The session key lives in memory only; closing the app mid-raid needs a re-approval.
- iOS possible (Xcode 26.2 installed), but R2 scope. Not started.
- Art: no asset packs chosen or imported yet (`client/ASSET_LICENSES.md` to be created).

## Setup already done on this Mac

- Rust 1.97, Solana CLI 2.3.13, Anchor CLI 0.32.1 (Homebrew) + 1.0.2 (avm), Node 24.
- Unity CLI 1.0.1 (`~/.unity`), signed in, Unity Personal licence active, Editor terms accepted for 6000.3.29f1.
- Unity 6000.3.29f1 with Android (SDK/NDK/OpenJDK) + WebGL, in `/Applications/Unity/Hub/Editor/`. Unity agent skills installed in `~/.claude/skills`.
- Android emulator `DeadDrop_Pixel` (Pixel 7, Android 15 arm64 Google Play) in `~/Library/Android/sdk`; Android SDK licence accepted.
- Test wallet in the emulator: Solana Mobile `fakewallet` (MWA v2.2.1).
