# Handoff prompt: continue Dead Drop

Copy everything below the line into Codex (or any coding agent) opened at the repo root
`/Users/rythme/developer/blockchain/deaddrop`.

---

You are the lead engineer on **WandFall**, a mobile extraction battle royale on Solana built on
MagicBlock, for MagicBlock's **Solana Blitz** (Entertainment Finance theme). Release **R0** from the PRD.
Phases 0–2 are complete. Devnet raid #14 verified two-client combat and a full Unity relic-to-payout
run. Phase 3 game feel and Phase 4 hosting, bots, and spectating are implemented with live checks
still pending. Use `docs/STATUS.md` for the playtest order and evidence.

## Read first, in this order (all in the repo)

1. `docs/STATUS.md`: **where we are, next steps, every address, commands, gotchas.** Your starting point.
2. `docs/decisions.md`: D1–D18. These override the PRD where they conflict. D16 covers the Veil Scholar
   and original spells, D17 covers game feel, and D18 covers lobbies and spectating.
3. `docs/prd.md`: what to build (its numbers and rules win, except where a decision overrides them).
4. `docs/architecture.md`: accounts, visibility, lifecycle.
5. `docs/spikes.md`: measured results and the problems already solved.
6. `docs/whitepaper.md`: the why (pitch, README, demo).

## Non-negotiable rules (from the project owner)

- **Devnet only. Never mainnet. No real funds anywhere in this repo.**
- **Ask the owner before:** deploying anything outside devnet, adding a paid service or paid asset,
  or changing core rules (raid length, player count, Collector rules).
- **Never commit keypairs, seed phrases or `.env` files.** `.gitignore` already covers `.keys/`,
  `*keypair*.json`, `.env*`, `client/Library`, `client/Builds`, `client/.utmp`, `client/Assets/Samples`.
- Commit early and often with clear messages. Every tunable number lives in the onchain `Config`
  (`Rules` in `programs/dead_drop_game/src/state.rs`). Money accounts are never delegated. No instruction
  can create loot (the 10,000-raid property test must keep passing).
- If a MagicBlock / Solana Unity SDK API differs from what the PRD assumes, follow the real API, record it
  in `docs/decisions.md`, and tell the owner.
- Be honest in reports: say when something only works in the emulator, on one device, or only in tests.
- No art, names or characters from existing games (no Free Fire or Granny assets). Free, properly licensed
  asset packs only; record each licence in `client/ASSET_LICENSES.md`.
- At the end of every session, **update `docs/STATUS.md`** (state, next steps, numbers, gotchas).
- After each phase, report: what works, what doesn't, numbers measured, decisions, what's next. Short.

## What "winning" needs (judges ask: would this break without MagicBlock?)

Each must be true, visible in the demo and explained in the README:
1. Ephemeral Rollup: real-time movement, shooting, crates and extraction as rollup transactions, no
   wallet popups mid-raid. ✅ Implemented in Unity with session-signed inputs and actions. See raid #14.
2. Private Ephemeral Rollup: bags hidden from players and chain readers; the Collector still knows who's
   richest. ✅ onchain.
3. VRF: spawns, crate contents, exits, storm, with proofs checkable after the raid. ✅ onchain (two draws:
   public on Solana, private inside the TEE).
4. Cranks: the Collector and storm advance onchain at 20 Hz. ✅
5. Session keys: one approval per raid. ✅ onchain + Unity spike.
6. Seeker: Android APK via Mobile Wallet Adapter + a WebGL link judges open in one tap. 🟡 An earlier
   build verified MWA in the emulator. The current Moonroot builds open offline practice in Chrome
   and on the Android emulator. A real Seeker test, browser-wallet join, and public demo link are pending.
7. Fun with 2 real players + bots. ⏳

## Play the current build

- **Practice Spells** is the offline mode. The newest local build is at
  `http://127.0.0.1:8789/WandFallWebGL/`.
- The Android playtest APK is at `client/Builds/Android/WandFall.apk`. The captioned video
  and subtitle file are in `client/Builds/WandFallDemo/`.
- **Play Free Raid** joins an open devnet lobby. Run `cd tools && npx tsx keeper/host.ts` to host
  Free Play. Once the first player joins, bots fill empty seats after about 15 seconds. The host
  starts and settles the raid, then opens the next lobby. Keep the host running.
- Add `--private` for **Join Code** and **Watch Raid** links. For a second device, pass
  `--web <reachable-build-url>` so the QR code points to a URL that device can open.
- Next, test the new game feel with two live players, verify kill-cam into spectating after a real
  elimination, and verify wallet joining from WebGL and haptics on a real Android device.

## Phase 2 regression checks

Stack: Unity **6000.3.29f1** (URP 3D) in `client/`, Solana Unity SDK pinned @ `bd0d30f`, Cinemachine
3.1.7, Input System only. Build with the Unity CLI (`~/.unity/bin/unity`) through editor scripts and batch
or `script eval` builds; keep scenes generated from code (see `client/Assets/DeadDrop/Editor/DeadDropBuild.cs`).

Use these checks when changing the Phase 2 client:

1. **Warehouse scene from data.** Editor script that generates the 3D map from
   `client/Assets/DeadDrop/Data/warehouse.json` (64×64 m, 1 tile = 1 m, `rows` uses `#` wall, `D` door;
   y in the JSON is south-positive: map JSON (x, y) → Unity (x, 0, -y) or document your mapping).
   Moonroot Grove renders this layout with doors driven by `Raid.doors`, relics, and exits.
2. **Player + camera.** Third-person character controller, Cinemachine third-person camera. Left stick =
   move (past 80% = sprint), right side = aim + fire. Landscape only.
3. **RaidNet.** Reuse `client/Assets/DeadDrop/Scripts/Chain/*` (PDAs, raw byte offsets verified against
   Anchor by `tools/keeper/check_offsets.ts`, builders for `join_raid` / `input` / `create_session_v2`,
   `TeeAuth`). `client/Assets/DeadDrop/Spikes/Spike5.cs` is a working one-approval + session-input flow.
   Send `input(tick, counter, mx, my, sprint, aim_x, aim_y)` at 20 Hz (units: cm; `mx/my` is the movement
   wanted since the last input; the program caps speed by elapsed ticks). Use **account subscriptions**
   (websocket) on the Private ER for the Raid + every PlayerState, not polling. Consider generating a full
   C# client from `target/idl/dead_drop_game.json` instead of raw offsets.
4. **Netcode (PRD):** predict your own movement instantly; show others 100 ms behind (interpolate the last
   two snapshots); reconcile when the confirmed position differs by more than 0.3 m; if the connection
   drops for more than 3 s, your character stands still.
5. **Lobby flow:** Play → Free Play lobby → one wallet approval (session token V2 + `join_raid` in one tx)
   → wait for Live → raid. The host runs lock, delegation, private setup, and settlement through the
   existing keeper and SDK.
6. **Multiplayer and browser:** raid #8 verified movement between the Android emulator and Unity Editor.
   Raid #14 verified combat and the relic payout with two Unity sessions in the Editor. Use
   `BuildWebGLCli` to build WebGL and verify **Practice Spells** in Chrome. Browser-wallet multiplayer
   still needs a live test.

Also check `fire` with 5° aim assist, two-second relic opening, bag actions, door interactions,
five-second extraction, the storm ring, and the Collector model and heartbeat. The HUD shows health,
armour, charges, the six-slot bag, minimap, timer, kill feed, and Collector warnings.

## Facts you'll need

- Devnet game program `EjcVLx5o2pDQVEmjhXnZoGvgsXTJcQcsntXy8KQmHCPi`, vault
  `GHoNCjGn2vz6DxcB4UAFJi1NgoV8ovPZDvf26gtwvpiC`. Private ER `https://devnet-tee.magicblock.app`
  (validator `MTEWGuqxUpYZGFJQcp8tLN7x5v9BSeoFHYWQQ3n3xzo`). Reading the TEE needs an auth token
  (`TeeAuth.GetToken` / SDK `getAuthToken`). Bags are readable only by the owner and their session key.
- Payer / upgrade authority: `~/.config/solana/civitas-deployer.json` (devnet test SOL only). A program
  upgrade needs ~4.4 SOL of temporary buffer; ask the owner for devnet SOL if short.
- Tests: `cd programs/dead_drop_game && cargo test --release` must stay green. Program builds:
  `~/.avm/bin/anchor-1.0.2 build --ignore-keys` (not the Homebrew `anchor`).
- Full devnet raid without Unity: `cd tools && npx tsx keeper/raid.ts --players 2 --bots 2`.
- Emulator: `~/Library/Android/sdk/emulator/emulator -avd DeadDrop_Pixel`; adb in
  `~/Library/Android/sdk/platform-tools/`; MWA test wallet `fakewallet` already installed.
- Unity Editor dialogs are invisible to you. If a build or close stalls, ask the owner what's on screen.
- The Unity Editor needs the owner's Unity sign-in + Personal licence (already active on this Mac). If
  your sandbox can't reach the Editor or the network, say so instead of working around it.

## How to work

Small steps, each verified (compile clean via `unity command console status`, play in the emulator or
WebGL, check the chain). Commit after each working step. Update `docs/STATUS.md` before you stop.
Ask the owner only for money, keys, mainnet, paid assets/services, or core rule changes.
