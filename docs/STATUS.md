# Dead Drop: status and where to continue

**Last updated:** 22 Nov 2026. Keep this file current at the end of every work session.

## Where we are

| Phase | State |
|---|---|
| 0. Risk spikes | ✅ All 6 passed (4 and 5 in the Android emulator: MWA connect + sign, then 1 approval → 50/50 session-signed inputs). Real Seeker/phone check pending |
| 1. Programs | ✅ Done. Both programs on devnet; 6 full raids run end to end |
| 2. Unity client | 🟡 Started. Unity project recreated as **URP 3D**, third-person, stylised semi-realistic (D12) |
| 3. Game feel | ⏳ Not started |
| 4. Bots, private lobbies, spectating | 🟡 Bots exist as TS scripts (`tools/bots`), not yet in Unity |
| 5. Demo + submission | ⏳ Not started |

## Next steps, in order

1. ~~Pick the 3D camera~~: **third-person like Free Fire**, stylised semi-realistic art. ✅ `client/` recreated from URP 3D (blank) with the Solana SDK, Cinemachine and the setup script.
2. ✅ **Spike 4 in the emulator**: MWA connect + sign verified (see `docs/spikes.md` §4). Still to do: one check on a real Android phone / Seeker.
3. ✅ **Spike 5 in Unity**: 1 wallet approval → 50/50 session-signed inputs on the Private ER (`docs/spikes.md` §5).
4. **Phase 2**: generated 3D Warehouse from `warehouse.json`. RaidNet (inputs to the Private ER, account subscriptions). Own-player prediction, others 100 ms behind, reconcile past 0.3 m. Two clients moving on one map.

## What exists and where

### Onchain (devnet only)
| Thing | Address / path |
|---|---|
| Game program | `EjcVLx5o2pDQVEmjhXnZoGvgsXTJcQcsntXy8KQmHCPi` (`programs/dead_drop_game`) |
| Vault program | `GHoNCjGn2vz6DxcB4UAFJi1NgoV8ovPZDvf26gtwvpiC` (`programs/dead_drop_vault`) |
| Config PDA | `Dk7oYsMaKcvfTRc7pSV7Sc99GVJkVCxjUqCCydb3L7S9` (PRD default rules) |
| Test token mint | `CHpF6UpGtznbBF3xVhmYDJ7SUuKH3jBGjv8KVKAAG4x7` (vault faucet) |
| Private ER (TEE) | `https://devnet-tee.magicblock.app`, validator `MTEWGuqx…` |
| Deploy/payer wallet | `~/.config/solana/civitas-deployer.json` (`Pga9oB2E…`), ~8.45 devnet SOL |

### Code
- `programs/dead_drop_game/src/sim.rs`: every game rule (pure functions). `lib.rs`: instructions.
- `programs/dead_drop_game/tests/`: 17 rule tests + 10,000-raid loot property test. Run `cargo test --release`.
- `tools/sdk`: TypeScript client for the full raid lifecycle.
- `tools/keeper/raid.ts`: runs a full devnet raid with players + bots (`npx tsx keeper/raid.ts --players 2 --bots 2`).
- `tools/mapgen/gen.ts`: the Warehouse map → Rust constants + `client/Assets/DeadDrop/Data/warehouse.json`.
- `client/`: Unity 6.3 LTS project, URP 3D. `Assets/DeadDrop/Editor/DeadDropBuild.cs` does setup and CLI builds.

### Docs
- `docs/prd.md`, `docs/whitepaper.md`: specs (extracted from your PDFs).
- `docs/spikes.md`: Phase 0 results with numbers.
- `docs/decisions.md`: every decision and why (D1–D12).
- `docs/architecture.md`: how the pieces fit.
- `docs/raids/raid-*.json`: records of each devnet raid.

## How to build and run

```bash
# programs (use Anchor CLI 1.0.2; the Homebrew `anchor` misreports program IDs)
~/.avm/bin/anchor-1.0.2 build --ignore-keys
cd programs/dead_drop_game && cargo test --release

# a full devnet raid
cd tools && npx tsx keeper/raid.ts --players 2 --bots 2

# Unity (CLI at ~/.unity/bin/unity)
unity open client
unity command script eval --code 'DeadDrop.EditorTools.DeadDropBuild.BuildAndroidCli();' --timeout 3000 --project-path client
```

## Key numbers measured

- Rollup throughput: 8 clients × 20 inputs/s = 158 tx/s, 0 lost (regular and private rollup).
- Input → state visible: p50 80 ms, p90 ~150 ms from this Mac. That's network round trip to Singapore; the rollup adds ~0–5 ms.
- Crank tick: 19.84–20.11 Hz on devnet.
- VRF inside the private rollup: callback in 349 ms.
- One wallet approval per raid. Raid end → payout: 7–11 s.
- Android APK (SDK wallet sample): 55 MB.
- Unity on emulator: 1 wallet approval per raid; session-signed input confirm p50 195 ms / p90 294 ms (polling, not yet subscriptions).

## Open issues

- The Collector caught every target in Free Play test raids. It now warns before catching (fixed); speed tuning waits for human playtests.
- Free Play test bots are crude: they shoot whoever is near.
- A real Seeker / Android phone check is still needed before submission (the emulator can't do Seed Vault).
- iOS: possible (Xcode 26.2 installed), but it's R2 scope. Not started.

## Setup already done on this Mac

- Rust 1.97, Solana CLI 2.3.13, Anchor CLI 0.32.1 (Homebrew) + 1.0.2 (avm), Node 24.
- Unity CLI 1.0.1 (`~/.unity`), signed in, Unity Personal licence active, Editor terms accepted.
- Unity 6000.3.29f1 with Android (SDK/NDK/OpenJDK) + WebGL, in `/Applications/Unity/Hub/Editor/`.
- Android emulator `DeadDrop_Pixel` (Pixel 7, Android 15 arm64 Google Play) in `~/Library/Android/sdk` (Android SDK licence accepted). Start it: `~/Library/Android/sdk/emulator/emulator -avd DeadDrop_Pixel`. adb: `~/Library/Android/sdk/platform-tools/adb`.
- Test wallet installed in the emulator: Solana Mobile `fakewallet` (MWA v2.2.1).
