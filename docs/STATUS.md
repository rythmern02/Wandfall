# WandFall: status and where to continue

**Last updated:** 27 Nov 2026, WandFall rebrand, spoken spells, and submission demo production. Keep this file current at the end of every work session.
**Handing over to another agent?** Give it `docs/HANDOFF_PROMPT.md`.

## Where we are

| Phase | State |
|---|---|
| 0. Risk spikes | ✅ All 6 passed. Spikes 4 and 5 passed in the Android emulator (MWA connect + sign; 1 approval → 50/50 session-signed inputs). **One real phone / Seeker check still owed** |
| 1. Programs | ✅ Done. Both programs on devnet. The 26 Nov playtest resumed and settled raid #21 |
| 2. Unity client | ✅ Core raid loop complete. Movement, combat, the private bag, doors, storm, Collector, kill feed, extraction and settlement are wired. In devnet raid #14 two Unity sessions traded hits, and the surviving Warden extracted the relic and received the recorded payout |
| 3. Game feel | 🟡 Built and checked in Play Mode with injected raid states: screen shake, hit marker, damage numbers, ELIMINATED popup, red screen edge (damage + Collector lock-on), haptics, footsteps (walk 4 m / sprint 20 m), extraction ring, 3 s kill-cam, results + RAID AGAIN. Collector heartbeat already scaled with distance. **Not yet felt in a live 2-player devnet raid or on a phone (haptics)** |
| 4. Bots, private lobbies, spectating | 🟡 `keeper/host.ts`: Free Play fills seats with 3 skill levels of bots after 15 s (raids #15, #16); private lobbies with code, link and QR (raid #17). Unity: BOT nameplates, JOIN CODE, WATCH RAID, `?raid=` / `?watch=` links, spectator follow and overview, watcher results. Watching verified live on devnet in the Editor. **Not yet:** spectate-after-death in a live raid, the browser-wallet join on WebGL, Android deep-link intent filter |
| 5. Demo + submission | 🟡 README, GitHub downloads, and a 2-minute captioned demo with live raid footage complete. The Vercel deployment and formal submission are pending. |

## Decisions that change the PRD (all in `docs/decisions.md`)

- **D4 One rollup:** the whole raid runs on the **Private Ephemeral Rollup (TEE)**, with read permissions per account. Bags, pouches and crate contents are private; the rest is public.
- **D12 3D:** Unity URP **3D**, **third-person camera like Free Fire**, **stylised semi-realistic** art from free licensed packs only. The onchain game stays a flat 64×64 m floor, unchanged.
- **D10 Storm:** each shrink moves toward one of the open exits.
- **D11 Collector:** it only catches after its 2 s lock-on warning. Speed tuning waits for human playtests.
- **D6 Latency:** the KPI is split into rollup time (met) and network round trip (~80–150 ms to Singapore).
- **Unity:** 6000.3.29f1 (6.3 LTS). Solana Unity SDK pinned to `main` @ `bd0d30f` (1.3.0, includes MWA v2).

## Next steps, in order

0. **Spoken spells are bundled.** Replacement clips go in `client/Assets/DeadDrop/Data/Spells/Voice/`. Run **WandFall → Generate Moonroot Grove** from a different open scene to bind new clip assets.
1. **Check a live elimination:** host Free Play with `npx tsx keeper/host.ts` and verify kill-cam into spectating after another Warden eliminates the player. Try a private lobby with two devices (`--private`).
2. **Finish Phase 3:** a live 2-player devnet raid with the new feel (`npx tsx keeper/unity.ts`), haptics on a real Android phone, then tune shake/flash strength from playtests. Include randomized dual-slot spell swaps and each consumable in playtest coverage.
3. Roll out Ward with compatible authoritative state and tests, then connect cosmetic-only rewards to confirmed extraction.
4. Test Android on a real phone / Seeker, including Mobile Wallet Adapter identity. Verify a browser-wallet join on the WebGL build.
5. Measure the rigged wizard and Moonroot Grove against the 60 fps mobile target.
6. Phase 5: README, demo script and video, submission.

## What exists and where

### Onchain (devnet only)
| Thing | Address / path |
|---|---|
| Game program | `EjcVLx5o2pDQVEmjhXnZoGvgsXTJcQcsntXy8KQmHCPi` (`programs/dead_drop_game`) |
| Vault program | `GHoNCjGn2vz6DxcB4UAFJi1NgoV8ovPZDvf26gtwvpiC` (`programs/dead_drop_vault`) |
| Config PDA | `Dk7oYsMaKcvfTRc7pSV7Sc99GVJkVCxjUqCCydb3L7S9` (PRD default rules, `raidsCreated` = 22 on 26 Nov) |
| Vault state / test token mint | `7JW2HifK…` / `CHpF6UpGtznbBF3xVhmYDJ7SUuKH3jBGjv8KVKAAG4x7` (faucet: 1,000 tokens per 60 s) |
| Free Play reserve | 1,300 test tokens before raid #9 (100 per raid + rollover) |
| Private ER (TEE) | `https://devnet-tee.magicblock.app`, validator `MTEWGuqxUpYZGFJQcp8tLN7x5v9BSeoFHYWQQ3n3xzo` |
| Deploy / payer wallet | `~/.config/solana/civitas-deployer.json` (`Pga9oB2E…`), ~8.30 devnet SOL. Upgrade authority for both programs |
| Raids on devnet | On 26 Nov, #0–#5, #7–#17, and #19–#21 were settled. #6 was cancelled. #18 was an empty lobby. Early records in `docs/raids/`; Unity raid evidence below |

### Code
- `programs/dead_drop_game/src/sim.rs`: every game rule as pure functions (the tests drive these). `lib.rs`: instructions. `contexts.rs`: accounts. `state.rs`: `Rules` (all tunables) + accounts. `map_data.rs`: generated.
- `programs/dead_drop_game/tests/`: `rules.rs` (17 tests), `property_loot.rs` (10,000 raids), `debug_raid.rs` (ignored tracer).
- `programs/dead_drop_vault/src/lib.rs`: money (377 lines).
- `tools/sdk/index.ts`: TypeScript client for the whole lifecycle (lobby → VRF → delegate → private setup → crank → end → settle).
- `tools/keeper/`: `setup.ts` (one-time), `raid.ts` (full raid with players + bots), `spike5.ts` (lobby for the Unity app; `--resume <id>`), `raids.ts` (list raids), `cancel.ts`, `status.ts`, `check_offsets.ts`.
- `tools/bots/brain.ts`: Free Play bot brain (same navigation graph as the Collector), 3 skill levels (`SKILLS`).
- `tools/keeper/host.ts`: Phase 4 host. Free Play matchmaker with bot fill, and private lobbies (code, link, QR).
- `tools/mapgen/gen.ts`: the Warehouse map → Rust constants + Unity JSON + `docs/map.txt`.
- `client/` (Unity 6.3 LTS, URP 3D):
  - `Assets/DeadDrop/Editor/DeadDropBuild.cs`: `Setup()` (SDK sample, TMP essentials, Input System only, Android player settings, Gradle template), `BuildAndroidCli`, `BuildWebGLCli`, `BuildSpike5Cli`, `CreateSpike5Scene`.
  - `Assets/DeadDrop/Scripts/Chain/DeadDropChain.cs`: program IDs, PDAs, verified raw byte offsets, builders for `join_raid`, `input`, `create_session_v2`.
  - `Assets/DeadDrop/Scripts/Chain/TeeAuth.cs`: Private ER auth token signed by the session key.
  - `Assets/DeadDrop/Spikes/Spike5.cs`: the working one-approval + session-input flow (reference for RaidNet).
  - `Assets/DeadDrop/Data/warehouse.json`: map, doors, crate spots, exits, spawns, waypoints, nav tables.
  - `Assets/DeadDrop/Data/Warehouse.unity`: generated Moonroot Grove build entry scene. Open it and choose **Practice Spells** to play offline. Walk straight toward the warm lanterns to enter the hollow. The **Dead Drop → Generate Moonroot Grove** menu recreates the scene.
  - `Assets/DeadDrop/Editor/ScholarAssets.cs` + `Data/Scholar/`: the Veil Scholar model, URP materials, animator (Idle/Walk/Run + upper-body Cast layer). Rebuild the model with `tools/art/veil_scholar.py` (needs the two Quaternius CC0 packs; see the script header).
  - `Assets/DeadDrop/Scripts/Gameplay/`: code-built Moonroot Grove, same ground-plane box collision as Rust, Cinemachine shoulder camera, movement and aiming, and the Free Play UI. Map cm `(x, y)` maps to Unity metres `(x / 100, 0, -y / 100)`.
  - `Assets/DeadDrop/Scripts/Gameplay/RaidClientSpectate.cs`: Phase 4 join code, launch links, lobby readout, spectator camera (follow / overview), watcher results. `RaidNet.Join(code)` / `RaidNet.Watch(code)`.
  - `Assets/DeadDrop/Scripts/Gameplay/RaidFeel.cs` + `RaidClientFeel.cs`: Phase 3 feel (shake, hit markers, damage numbers, red edge, haptics, footsteps, extraction ring, kill-cam, results + RAID AGAIN). `Assets/Plugins/WebGL/DeadDropHaptics.jslib`: browser vibration.
  - `Assets/DeadDrop/Scripts/Chain/RaidNet.cs`: one transaction for join and session creation, Private ER websocket subscriptions including the local player's private bag, and a single account snapshot per subscription to close the initial-state race.
  - In Free Play, use **E** or the contextual button to open a nearby relic or start extraction at an open exit. The HUD shows the authoritative countdown, six-slot bag, health, armour, and raid clock.
  - **E** also interacts with doors, pouches and dropped bags. On desktop, **B** releases the cursor to select a private bag slot and use or drop it. Mobile uses the same buttons, with a separate Recharge button. The kill feed reads the public raid log.
  - The north-up minimap shows the current storm in blue, the upcoming circle as a dashed amber line during the configured warning window, open exits in mint, and the awake Collector in red. Exit beacons and the Collector model appear in the grove. The Collector heartbeat rises with proximity, and the hunted Warden gets a directional warning.

### Docs
- `docs/prd.md`, `docs/whitepaper.md`: specs (from your PDFs). `docs/map.txt`: the map in ASCII.
- `docs/spikes.md`: Phase 0 results with numbers. `docs/img/`: spike screenshots.
- `docs/decisions.md`: every decision and why (D1–D12).
- `docs/architecture.md`: how the pieces fit, accounts and visibility.
- `docs/raids/raid-*.json`: devnet raid records.
- `docs/HANDOFF_PROMPT.md`: prompt for another AI agent to continue.

## How to build and run

The latest local [WandFall WebGL build](http://127.0.0.1:8789/WandFallWebGL/) is in `client/Builds/WandFallWebGL/`.
The WandFall Android playtest APK is at `client/Builds/Android/WandFall.apk`.
The captioned demo video and SRT are in `client/Builds/WandFallDemo/`.
**Practice Spells** is the offline mode. **Play Free Raid** needs a running host and an open devnet
lobby. From the repo root, run `cd tools && npx tsx keeper/host.ts` and leave it running.
One player can join with a funded devnet wallet and bots fill the open seats after about 15 seconds.
The recorded tests reached live play in 31–34 seconds after the first join.

For private play, use `keeper/host.ts --private` and the app's **Join Code** or **Watch Raid** buttons.
Use `--web <reachable-build-url>` for QR codes meant for other devices. WebGL wallet joining still
needs a live test.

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
npx tsx keeper/host.ts                                       # Free Play host: lobby → bots after 15 s → raid → settle → repeat
npx tsx keeper/host.ts --private --seats 4 --collector off   # private lobby: prints code, link, big-screen link, QR
npx tsx keeper/unity.ts                                      # (older) two Unity wallets, no bots

# Unity (CLI: ~/.unity/bin/unity; add it to PATH)
unity open client && unity status --until-ready --project-path client
unity command script eval --code 'DeadDrop.EditorTools.DeadDropBuild.Setup();' --timeout 600 --project-path client
unity command script eval --code 'DeadDrop.EditorTools.DeadDropBuild.BuildAndroidCli();' --timeout 3000 --project-path client
# Switch to the platform first, then wait for Unity to import and compile.
unity command script eval --code 'UnityEditor.EditorUserBuildSettings.SwitchActiveBuildTargetAsync(UnityEditor.BuildTargetGroup.WebGL, UnityEditor.BuildTarget.WebGL);' --project-path client
unity command script recompile_status --project-path client
unity command script eval --code 'DeadDrop.EditorTools.DeadDropBuild.BuildWebGLCli();' --timeout 3000 --project-path client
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
- Unity Warehouse Play Mode: synthetic sprint moved the operator from X 10.50 m to 62.70 m, stopping at the boundary. A direct wall-slide probe was blocked at X 131 cm. Cinemachine followed the moving operator.
- Devnet raid #8: Android emulator joined with one transaction approval through Fake Wallet after a wallet timeout and app restart. The second Unity client ran in the Editor using an existing disposable devnet signer in a temporary test harness. The Editor observed all three account subscriptions and rendered the Android player at the rollup coordinates.
- Raid #8 reached Settled at tick 2820. Final base PlayerStates confirm editor spawn (250, 2550) → (2466, 2416) cm, counter 2242, and Android spawn (4050, 6150) → (4174, 6274) cm, counter 1260. These are settled single-raid observations.
- Account offsets matched Anchor against devnet raid #5, including the 50 ms tick interval, 400 / 600 cm/s movement rules, crate openings, exit selection, door states and player aim.
- Rust release suite: 22 tests passed, 2 diagnostic tests ignored. The 10,000-raid loot-conservation test took 76.78 s.
- Warehouse Android APK: 55.4 MB (55,412,991 bytes) at `client/Builds/Android/DeadDrop.apk`. The final art build launched and accepted touch practice movement on the Android 15 emulator. Real-device performance remains unmeasured.
- Moonroot Grove Play Mode: the Veil Warden walked from (18.10, 0, −32.60) m through the lit hollow at (24.88, 0, −32.60) m and out at (28.28, 0, −32.60) m. The north buttress stopped movement at x=23.60 m. The static grove has 194 mesh batches and 408,038 total triangles across the entire map, including off-screen geometry. Mobile frame rate is unmeasured.
- Moonroot spellbook Play Mode: verified Spark, Scatter, and Beam selectors, distinct trace geometry and cast poses, and active audio playback. Ward still spends its single six-second practice charge and now has a cast gesture and chime.
- Devnet raid #9: the rollup confirmed three Unity Spark casts (12 → 9 charges at next-fire tick 875). Unity subscribed to the bot's state and received its next-fire tick 81. The raid settled. This test checked cast submission, charge consumption, and remote state delivery. It did not check hits or play the remote effects under a second Unity client.
- Devnet raid #10: Unity moved to relic slot 2, started opening at tick 189, showed the two-second countdown, and received the relic through its session-authenticated bag subscription. The bot's bag read was denied. The Collector caught the Warden before extraction and the raid settled at tick 1980 with zero extractions.
- Unity extraction replay: verified exit visibility at tick 1800, the five-second countdown, interruption on damage or leaving range, and the extracted result through raid end. All four interaction instructions matched Anchor's data, PDA order, and account flags. Unity extraction against a live rollup still needs a successful exit run.
- This pass's Rust release suite passed 22 tests with two diagnostics ignored. The 10,000-raid loot-conservation test took 117.02 s.
- Local raid-loop WebGL build: 30.8 MB, final rebuild in 93 s. Open `http://127.0.0.1:8789/RaidLoopWebGL/` and choose **Practice Spells** for offline play. Relic and extraction prompts appear in a live raid.
- Raid navigation replay: the next circle and warning appeared at the 10-second threshold, the outside-circle warning and three beacons appeared at the expected ticks, and only the targeted Warden saw the two-second lock-on. The Collector heartbeat played up close and stopped during stun. Anchor's decoder matched the new storm and Collector offsets against settled raid #10.
- Devnet raid #11: Unity showed `STORM SHIFT IN 10s` and three extraction beacons when observed at tick 1803. The first attempt's acknowledgment outlasted the three-second client window. The retry started at tick 3352 and Unity observed Extracted by tick 3465 at 100 HP. The raid settled at tick 4800 with extracted mask 1. This run used an empty bag and verified no payout. The client now allows six seconds for interaction acknowledgment. All 17 Rust raid-rule tests passed.
- Moonroot navigation WebGL build: 30.8 MB, built in 419 s. Open `http://127.0.0.1:8789/MoonrootHazardsWebGL/`. **Practice Spells** is available offline. The new raid cues run from live Free Play state.
- Devnet raid #12 confirmed the Unity door toggle and settled without an extraction. In #13 the controlled test route stalled and settled without a payout.
- Devnet raid #14 used the existing private settings for a controlled test with a slower storm and the Collector disabled. Two independent Unity session clients in the Editor handled combat, while a test driver guided movement. Unity opened a relic, dropped it and recovered it via the context action. The second client reduced the first Warden from 100 HP to 80. The first observed the remote cast and eliminated the second with Spark Wand at tick 614, which appeared in the live kill feed. Extraction started at tick 1804 and settled with mask 1. The loot value, payout account field and recipient token balance increase all matched at 3,699,226 base units (3.699226 devnet test tokens). This was a controlled private test, not a browser-wallet or open Free Play payout test.
- All 22 Rust release tests passed, including the 10,000-raid loot-conservation test. Two diagnostics remain ignored.
- 26 Nov regression pass: the new bronze moon dial, approach stones, and night sky rendered in Unity. Offline practice rendered the Veil Scholar and confirmed both offensive spells and single-use Custos Lucis. Controlled Unity snapshots verified kill-cam into spectating, spectate into results, requeue with a counter-zero snapshot, release of old avatars, cancelled-lobby recovery, and extraction results when the final raid snapshot arrives before the player snapshot.
- The 26 Nov WebGL build was 34.6 MB and built in 210 s with zero build errors. Chrome entered **Practice Spells** and rendered the new hollow entrance with the Veil Scholar.
- The 27 Nov Android APK was 58.9 MB and built in 49 s with zero build errors. The emulator opened **Practice Spells**, selected Mortis Verbum, cast it with touch, and showed the Custos Lucis countdown and spent state. The Android player bypasses camera post-processing and shades fern leaves separately to correct emulator washout. A real-device check is pending.
- The 27 Nov reference art pass added a skinned mantle and belt to the Blender-authored Veil Scholar, bronze trim, amethyst clusters and moonviolets, banners, a larger moon dial, wet slate, warmer lantern bounce, and a Cinzel lobby. Unity Play Mode verified the character controller's four clips and the transition from the lobby to Practice Spells.
- The reference WebGL build was 34.6 MB and built in 206 s with zero build errors. Chrome loaded Practice Spells and rendered the updated grove.
- The reference Android APK was 59.0 MB and built in 77 s with zero build errors. The emulator rendered the new scene and entered Practice Spells by touch. A real-device check is pending.
- WandFall build: Unity WebGL and Android compiled with zero errors. Playwright recorded the new lobby, movement, both selectable practice casts, and the guardian. The Android emulator opened Practice Spells and cast the guardian by touch. Browser spectating showed scripted devnet raid #24 and its results. [Raid #24 evidence](raids/raid-24.json)
- The revised demo uses recorded gameplay throughout. Devnet raids #25 and #26 confirmed crate contents and duel damage, #27 confirmed the Collector catch, and #29 confirmed extraction with the player’s relic, using the existing private lobby settings with the Collector disabled and a slower storm. The capture used a scoped devnet test wallet and scripted test participants. These checks are separate from a browser extension wallet or a human playtest.
- The 2-minute cut uses chapter-length narration, shorter waits, and a 50 fps export with motion interpolation on selected camera shots. The game builds are available in [v0.1.0](https://github.com/rythmern02/Wandfall/releases/tag/v0.1.0). The new demo and subtitles are in [v0.1.1](https://github.com/rythmern02/Wandfall/releases/tag/v0.1.1).
- Devnet raid #21: the updated host resumed its existing four-seat lobby. One Unity player joined through Play Free Raid using a disposable Editor signer. Three bots filled the seats, and the raid went live 31.9 s after the first join. Unity received bot state and confirmed movement. A separate public watcher received player state without a bag subscription. The raid settled at tick 4800 and Unity showed results. The player survived, so post-death spectating was checked with controlled snapshots.
- Phase 2 local WebGL preview: 30.8 MB in 185 s with Unity's Build Times profile for the local build. Open `http://127.0.0.1:8789/PhaseTwoWebGL/` and choose **Practice Spells** for offline play. The live combat and payout verification used the Unity Editor.
- Moonroot spellbook WebGL preview: 30.8 MB, built in 184 s. Chrome opened **Practice Spells** in Moonroot Grove and accepted keyboard spell selection. All four sounds were checked in the Unity Editor. The local browser entry is `http://127.0.0.1:8789/SpellbookWebGL/`.
- Earlier Moonroot Grove WebGL preview: 30.7 MB, built in 189 s and opened in Chrome. Open `http://127.0.0.1:8789/MoonrootWebGL/` and choose **Practice Spells**.
- Earlier Veil Warden WebGL preview: 30.1 MB, built in 177 s. Open `http://127.0.0.1:8789/WizardWebGL/` and pick **Practice Spells**. Chrome loaded the wizard and practice HUD. Unity Play Mode verified walk, sprint, right strafe, idle, the Spark effect, and Ward expiry with the charge spent.
- Warehouse WebGL build: 22.8 MB of compressed player files, 225 s for the final build. Entry: `client/Builds/WebGL/index.html`. Serve it over HTTP, for example `python3 -m http.server 8789 --bind 127.0.0.1 --directory client/Builds` and open `http://127.0.0.1:8789/WebGL/`. Chrome rendered the Warehouse and entered practice. Browser-wallet multiplayer remains unverified.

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
- Art: the outdoor raid takes place in Moonroot Grove. The player is the **Veil Scholar** (Quaternius CC0 body/face/hair + original Veil Academy uniform, `tools/art/veil_scholar.py`, 19k tris) with the library's real cast animation on an upper-body layer. **Practice Spells** offers **Torpora** (1) and **Mortis Verbum** (2), plus **Custos Lucis** (Q, six-second single-use guardian preview). Slot 2 (rifle) is hidden because it never drops in R0. Spoken incantations wait for your ElevenLabs clips. Live casts follow the equipped loadout and use 5° client aim assist. Remote Spark delivery passed in raid #14. Live Ward and extraction cosmetics are pending. Asset sources are tracked in `client/ASSET_LICENSES.md`.
- The pinned SDK requires WebGL to be the active Unity target when building WebGL. The SDK then imports the wallet UI prefabs and xNFT template automatically. Those generated copies are gitignored.
- The current prototype starts a new session from the title screen. A raid results flow and requeue are still due.

## Setup already done on this Mac

- Rust 1.97, Solana CLI 2.3.13, Anchor CLI 0.32.1 (Homebrew) + 1.0.2 (avm), Node 24.
- Unity CLI 1.0.1 (`~/.unity`), signed in, Unity Personal licence active, Editor terms accepted for 6000.3.29f1.
- Unity 6000.3.29f1 with Android (SDK/NDK/OpenJDK) + WebGL, in `/Applications/Unity/Hub/Editor/`. Unity agent skills installed in `~/.claude/skills`.
- Android emulator `DeadDrop_Pixel` (Pixel 7, Android 15 arm64 Google Play) in `~/Library/Android/sdk`; Android SDK licence accepted.
- Test wallet in the emulator: Solana Mobile `fakewallet` (MWA v2.2.1).
