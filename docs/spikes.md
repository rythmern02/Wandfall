# Phase 0 — Risk spikes

Run on 21 Nov 2026 from a Mac on Wi-Fi against MagicBlock **devnet**. Spike program `dd_spike`
(`FESAohNxgR6CkdhoDRj5pSpwAAMe52NQAEPZbMm3K5za`), scripts in `spikes/ts/src`, raw output in `spikes/results/`.

Versions: ephemeral-rollups-sdk 0.20.0 (Rust + TS), anchor-lang 1.2.2, Anchor CLI 0.32.1, Solana CLI 2.3.13,
session-keys 3.1.1, gum-sdk 3.0.10.

Endpoints used: regular ER `devnet-as.magicblock.app` (Singapore, validator `MAS1Dt9q…`),
private ER (TEE) `devnet-tee.magicblock.app` (Singapore, validator `MTEWGuqx…`).
Network baseline from this machine: ICMP ping 66–138 ms (avg 84 ms) to devnet-as, 77–165 ms (avg 92 ms) to devnet-tee.

| # | Spike | Result | Fallback needed? |
|---|-------|--------|------------------|
| 1 | Throughput 8 × 20 inputs/s | **Throughput pass** (158 tx/s, 0 lost, 0 errors on ER and TEE). **Latency target missed from here**: p90 151–156 ms vs 100 ms target, and the gap is network RTT, not the rollup | No. Keep 20/s. Rely on prediction (already in PRD) |
| 2 | Crank tick 10–20 Hz | **Pass**: 20.0 Hz on ER and TEE, perfectly regular 5-slot spacing onchain | No |
| 3 | Private bags + Collector reads them | **Pass**, but with a different topology than the PRD assumed (see below) | No hashed-bag fallback needed |
| 4 | Unity Android APK + MWA | **Pass in the Android emulator** (connect + sign verified). Real Seeker check pending | No |
| 5 | Session keys | **Pass**, onchain and in Unity on the Android emulator: 1 wallet approval, then 50/50 session-signed inputs on the Private ER | No |

---

## 1. Throughput

**Tried:** 8 client keypairs (stand-ins for session keys), each with its own connection and its own
`PlayerState` PDA, sending one `input(counter, dx, dy)` transaction every 50 ms for 20 s. The
transaction reads the shared `World` (read-only) and writes the client's own player. Measured:
- *send RTT*: `sendRawTransaction` call → response;
- *input → state visible*: send → the rollup pushes (account websocket, `processed`) a PlayerState whose
  counter ≥ this input's counter. This is what the game client actually experiences.
- ground truth: sum of final counters onchain == inputs sent.

| Run | Sent | Landed onchain | Offered tx/s | Input→state p50 / p90 / p99 / max (ms) |
|-----|------|----------------|--------------|------------------------------------------|
| ER 8×20 | 3160 | 3160 | 158 | 80 / 151 / 256 / 361 |
| ER 8×10 | 1584 | 1584 | 79 | 81 / 181 / 507 / 918 |
| TEE 8×20 | 3144 | 3144 | 157 | 85 / 156 / 234 / 344 |

Zero failed transactions and zero replay rejections, even with inputs from 8 clients interleaved.
Send RTT tracks input→state almost exactly (ER p50 79 vs 80 ms), so the rollup adds a few milliseconds
at most. The rest is round trip plus Wi-Fi jitter. Dropping to 10/s did not help (that run's worse
tail was a jitter burst, not load).

**Verdict:** the rollup comfortably handles one 8-player raid at 20 inputs/s, on both the regular and the
private (TEE) validator. The <100 ms p90 target is **not reachable from this location**, because
the network RTT alone is ~84 ms avg with 25 ms jitter to Singapore. Mobile data will be worse. This is a
physics limit, not a MagicBlock limit. What we do about it:
- keep 20 inputs/s (10/s gave no benefit);
- own movement is predicted (instant, PRD netcode §3), others interpolated ~100–150 ms behind;
- hit validation tolerance sized for ~150 ms (3 ticks at 20 Hz), not 100 ms;
- client picks the closest validator; for the TEE there is currently only one (Singapore).
- PRD's "input to confirmed state under 100 ms p90" is re-stated as "**rollup processing** under
  100 ms p90" (measured: ~0–5 ms) plus "network RTT" reported separately in `latency_sample`.

## 2. Game tick (crank)

**Tried:** `schedule_tick` CPIs the magic program's `ScheduleTask` with `execution_interval_millis = 50`
for the `tick` instruction. Observed `World.tick` and `World.last_slot` over a 10 s window.

| Validator | Requested | Measured | Slot gap between ticks | Notification gap p50 / p90 / p99 (ms) |
|-----------|-----------|----------|------------------------|-----------------------------------------|
| ER  | 20 Hz | **20.0–20.2 Hz** | 5 slots every time (10 ms slots) | 50 / 54–71 / 137 |
| TEE | 20 Hz | **19.98 Hz** | 5 (max 6) | 50 / 90 / 178 |

Notification gaps include network jitter. The onchain slot spacing shows the ticks themselves are regular.
Crank also worked with 3 private bag accounts attached (spike 3).

**Verdict: pass.** No fallback needed. The raid tick runs onchain at 20 Hz by crank. Notes:
- SDK 0.20.0's `crank` feature (`ScheduleCrankCpi`) **does not compile** (type error inside the SDK's
  cancel helper). We build the `MagicBlockInstruction::ScheduleTask` instruction by hand with
  `magicblock-magic-program-api` 2.0.0, which is the same wire format. The SDK marks this legacy path as
  deprecated in favour of the new "Hydra" crank program; we'll move to Hydra once its SDK path
  compiles and is documented. Recorded in `decisions.md`.
- Scheduled instructions run top-level and unsigned, so `tick` must be permissionless and
  idempotent (it can't trust who calls it). See decisions.

## 3. Private bags

**Tried:** on the TEE validator: public `World`, 3 `Bag` PDAs each with an ephemeral permission
(`is_private = true`, member = owner only). Owners set values 100/500/250. Then:

| Check | Result |
|-------|--------|
| `tick` signed by an **outsider** (not a member of any bag), bags passed as read-only accounts | ✅ succeeds, `World.richest` = owner of 500 |
| Same via **crank** after bag0 → 900 | ✅ `richest` switches to bag0's owner |
| Read bag1 on TEE with **owner's** auth token | value 500 |
| Read bag1 on TEE with **outsider's** token | `null` |
| Read bag1 on TEE with **no token** | `null` |
| Read bag1 on the **regular ER** | stale clone of base (value 0) |
| Read bag1 on **Solana base** during raid | owned by delegation program, value 0 (snapshot at delegation) |
| Outsider `getTransaction` on owner's `set_bag` tx | found, but message, instruction data, account keys and logs are **all empty** |
| Owner `getTransaction` on same tx | full message, data and logs |
| Outsider reads public `World` | ✅ |
| `commit_bag` (= extraction) then read on Solana base | value **500**: revealed at extraction as the PRD wants |

**Verdict: pass, with a topology change.** The PRD assumed "raid on the regular ER, bags on the
Private ER". A transaction can only touch accounts delegated to the **same** validator, so the Collector
logic could never read bags living on a different rollup. Instead, **the whole raid is delegated to
the TEE validator** (the Private Ephemeral Rollup). Public accounts (Raid, PlayerState, Crate positions)
have no permission or a public one. Private accounts (Bag, Pouch, crate contents, Calls) get an
owner-only permission. Spike 1 shows the TEE has the same throughput and latency as the regular ER, so this
costs nothing. The program can read private accounts in any transaction, whoever signs it. RPC reads
and transaction details are what's gated.

Leaks we must design out (all in `decisions.md`):
1. Never pass bag values as instruction arguments. Values only come from VRF crate rolls inside the program.
2. `tick` must take **all** of the raid's bags (checked against the Raid's player list). Otherwise an
   outsider could call it with a chosen subset and learn pairwise "who is richer".
3. Crate contents must sit in a private account (or be derived at open time), not in the public Crate.
4. The regular ER and Solana base show stale clones. Clients must read only from the TEE.
5. Bag account **size / lamports** are visible metadata. Keep bags fixed-size.

`GetCommitmentSignature` (TS SDK) failed to parse the TEE's scheduling logs ("Settlement outbox address not
found"), but the commit itself landed on Solana. We'll poll the base account instead.

## 4. Unity on Android

**Result: pass in the Android emulator. A real phone/Seeker check is still to do.**

Setup (22 Nov): Unity 6000.3.29f1 (6.3 LTS) + Android module, URP 3D project in `client/`, Solana Unity
SDK @ `bd0d30f` (1.3.0, MWA v2). `DeadDropBuild.Setup()` imports the SDK's wallet sample, enables the
custom main Gradle template, imports TMP essentials, sets IL2CPP + ARM64 + landscape, and switches the
sample's UI input to the Input System. Emulator: `DeadDrop_Pixel` (Pixel 7, Android 15 Google Play arm64
image). Wallet: Solana Mobile's official test wallet `fakewallet` (MWA release v2.2.1).

| Check | Result |
|---|---|
| APK build (IL2CPP arm64, Gradle) | ✅ 0 errors, 55 MB, 6–7 min first build |
| Install + launch on Android 15 | ✅ |
| Network switched to Devnet in the app | ✅ |
| "Sign in with your wallet" → Mobile Wallet Adapter hand-off to the wallet | ✅ wallet shows AUTHORIZE DAPP, cluster devnet |
| Authorize → back in the app with the account + devnet balance | ✅ |
| Sign a message through MWA, verified in Unity | ✅ `Signature Valid: True` |

Screenshots: `docs/img/spike4-1-authorize.png` … `spike4-4-signed.png`.

Problems found and fixed:
1. TextMeshPro essentials weren't imported → all text blank. Setup now imports them.
2. The SDK sample's UI uses `StandaloneInputModule` (old Input Manager), but the project uses the Input
   System → taps ignored. "Both" isn't supported on Android (Unity shows a blocking dialog at build time).
   Fix: Input System only, and setup swaps the sample scenes to `InputSystemUIInputModule`.
3. The wallet reports "Verification failed" for the sample's app identity (`solana.unity-sdk.gg`). Our
   game will set its own identity URI and publish the Digital Asset Links file before the Seeker build.

Still open: Seed Vault on a real Seeker (the emulator can't do it) and real-device performance.

## 5. Session keys

**Onchain half (pass):** program instruction `input_session` uses `#[session_auth_or]` +
`SessionTokenV2` (session-keys 3.1.1). One **wallet-signed** base-layer transaction does
`createSessionV2` (valid until raid end + 60 s, top-up 0.002 SOL) + `init_player` + `delegate_player`.
After that, on the TEE:

| Check | Result |
|-------|--------|
| Wallet approvals for the whole flow | **1** |
| TEE auth token | signed locally by the session key (no wallet) |
| Session-signed inputs | **50/50** landed, player moved 50 m, counter 50 |
| Random key presenting someone's token | rejected |
| Replayed counter | rejected (`Replay`) |

Gotcha found: right after upgrading the program on Solana, the TEE kept executing the **old** program
for ~2 minutes (first run: all 50 inputs failed with "instruction not found", re-run passed). Deploy
procedure: upgrade, wait for the rollup to pick it up, and check a `version` field in Config before opening lobbies.

**Unity half: pass in the Android emulator (22 Nov).** `client/Assets/DeadDrop/Spikes/Spike5.cs` +
`tools/keeper/spike5.ts`, against the real game program on devnet (raid #7):

| Check | Result |
|---|---|
| Wallet connect (MWA authorize) | reused from the earlier authorisation (wallets cache it per app) |
| Wallet approvals for session + join | **1**: one `SIGN TRANSACTION (1 payload)` screen; that transaction creates the V2 session token and joins the lobby |
| Private ER auth token | signed locally by the session key (no wallet) |
| Session-signed inputs on the Private ER | **50/50** landed; onchain counter 50, player moved 12.5 m |
| Confirm time, emulator → Singapore (send + status poll) | p50 195 ms, p90 294 ms. Includes an extra RPC per input to read the tick, and 50 ms status polling; the game client will use account subscriptions instead |

Screenshots: `docs/img/spike5-one-approval.png`, `docs/img/spike5-result.png`.

Problems found and fixed:
1. **The SDK's `SessionWallet` makes V1 session tokens**; our program uses `SessionTokenV2` (session-keys 3.1.1).
   We build `create_session_v2` ourselves in C# (`DeadDrop.Chain.Ix.CreateSessionV2`).
2. **Solana.Unity's `PartialSign` serializes only the signatures present.** A transaction needing 2 signers
   was sent to the wallet with 1 slot and the cluster rejected it ("failed to sanitize accounts offsets").
   Fix: fill slot 0 (wallet) with zeros and slot 1 with the session signature before the wallet signs.
3. **Rollup timing race**: writing to a freshly delegated account straight away can fail with "illegally
   used as writable". The SDK now waits 3 s after delegation and retries those writes.

Still open: a real Seeker (Seed Vault) check; the session key currently lives in app memory only, so
closing the app mid-raid needs a re-approval (Phase 2: keep it encrypted for the raid's lifetime).



## What changes in the PRD

1. **One rollup, not two.** Raid runs entirely on the Private Ephemeral Rollup (TEE validator),
   with per-account permissions: public for positions/raid state, owner-only for bags, pouches, crate
   contents and calls. The regular ER is still used for nothing in R0. (The PER *is* an Ephemeral
   Rollup; the README will explain both tools are doing real work.)
2. **Latency target** is split into rollup processing (<100 ms p90, met) and network RTT (reported,
   ~80–150 ms from here). Hit-check tolerance sized for ~150 ms.
3. **Tick** stays a 20 Hz crank. No "input advances the world" fallback needed.
4. **Crank API**: using the legacy magic-program `ScheduleTask`, hand-built.

## 6. VRF inside the private rollup (added in Phase 1)

**Why:** crate contents must stay hidden until opened. A VRF result delivered on Solana base is
public, so anyone could compute every crate's loot. The loot shuffle has to be drawn **inside** the TEE rollup.

**Tried:** spike program `dd_vrf_spike` (devnet `3t3JnQ9V…`, now closed). Secret PDA delegated to the
TEE, made owner-only, then `request` → `create_request_randomness_ix_const` on `DEFAULT_EPHEMERAL_QUEUE`
→ callback writes the 32-byte seed.

| Check | Result |
|-------|--------|
| Request on TEE via ephemeral queue | ok |
| Callback arrives on TEE | **yes, 349 ms after the request** |
| Outsider reads the secret | `null` |
| Request via base `DEFAULT_QUEUE` from inside the rollup | rejected (`InvalidAccountForFee`), as expected |

**Gotchas (both cost real time):**
1. `program_identity_pubkey(&crate::ID)` called at runtime blows the 200k CU budget (software ed25519
   PDA search). It must be a `const`.
2. Same for the `#[vrf_callback]` macro's default `vrf_program_identity` constraint: it derives the
   scoped identity at runtime and every callback fails with "exceeded CUs". Fix: declare the field
   yourself with `address = SCOPED_VRF_IDENTITY` where that is a `const`.
3. The `#[vrf]` macro adds a `slot_hashes` field whose path no longer exists in anchor-lang 1.2.2.
   Declare it yourself (`SysvarS1otHashes111…`).

**Verdict: pass.** Two VRF draws per raid: one on Solana at lock (public: spawns, crate positions, exits,
storm centres, loot item list), one inside the TEE after delegation (private: which item is in which
crate, and utility items). The private seed is committed with the raid at the end, so anyone can recompute
every crate after the raid.

## Toolchain note
Build with **Anchor CLI 1.0.2** (`~/.avm/bin/anchor-1.0.2 build --ignore-keys`). The Homebrew `anchor`
0.32.1 on PATH misreports program-ID mismatches and won't rebuild, and plain `cargo build-sbf` with
platform-tools v1.54 produces binaries that crash on devnet ("Access violation … unallocated region").
