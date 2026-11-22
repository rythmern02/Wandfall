# Decisions log

Newest last. Each entry: what we chose, why, and what it replaces.

### D1. Docs format (Phase 0)
`docs/prd.md` and `docs/whitepaper.md` were generated from the PDFs with `pdftotext -layout`, since the
`.md` exports weren't in the repo. Diagrams are transcribed at the end of `prd.md`. The PDFs remain the original.

### D2. Toolchain: Anchor 1.x + ephemeral-rollups-sdk 0.20.0
MagicBlock's current examples (Nov 2026) use anchor-lang 1.x. SDK 0.20.0 requires anchor-lang ≥1.2.2.
We use anchor-lang 1.2.2, SDK 0.20.0, session-keys 3.1.1, `@magicblock-labs/ephemeral-rollups-sdk` 0.20.0
and `@coral-xyz/anchor` 0.32.1 (TS). The installed Anchor CLI 0.32.1 builds these fine with Solana 2.3.13
platform tools. MagicBlock's examples recommend Solana 3.1.9 + Anchor CLI 1.0.2. Anchor CLI 1.0.2 is
installed under avm, but switching the global Solana CLI would affect your other projects, so we
didn't. Revisit if a build breaks.

### D3. Crank via hand-built `ScheduleTask`
SDK 0.20.0's `crank` feature fails to compile (`ScheduleCrankCpi` cancel helper type error). We build
`MagicBlockInstruction::ScheduleTask` with `magicblock-magic-program-api` 2.0.0 + bincode, the same
bytes the SDK would produce. The SDK flags this path as deprecated in favour of the Hydra crank program
(`eHyd5BU8…` on ER). Move once the Hydra path compiles and is documented.

### D4. The whole raid runs on the Private Ephemeral Rollup (changes PRD "Onchain design")
PRD: raid on regular ER, bags on Private ER. Not possible: a transaction can only use accounts delegated
to the same validator, so the Collector (in `tick`) couldn't read bags on another rollup. Spike 3 showed
the program *can* read owner-only permissioned accounts on the TEE in any transaction, and spike 1
showed the TEE matches the regular ER for throughput and latency. So Raid, PlayerState, Crate, Bag, Pouch
and Calls are all delegated to the TEE validator. Visibility is per account:
- public (no permission): Raid, PlayerState, Crate (position + opened flag);
- owner-only: Bag, Pouch (no members until picked up), crate contents, Calls.
The regular ER validators are not used in R0.

### D5. Privacy rules that follow from D4
1. No instruction takes a bag/loot value as an argument. Values only come from VRF results inside the program.
2. `tick` must be passed every bag in the raid, in Raid's player order (validated). This stops subset
   queries that would leak "who is richer than whom".
3. Crate contents are not stored in the public Crate account.
4. Bags are fixed-size accounts. No realloc, so size never leaks item count.
5. Clients read only from the TEE endpoint with an auth token. Base and regular ER show stale clones.

### D6. Latency target restated
<100 ms p90 input→confirmed isn't reachable over the network from here (RTT ~84 ms avg to Singapore, plus
jitter). We keep 20 inputs/s, predict own movement, show others ~100–150 ms behind, and size hit
tolerance for 150 ms (3 ticks). The KPI is split: rollup processing time (met) and network RTT (reported).

### D7. Program upgrades and rollup cache
After a program upgrade the TEE ran the old binary for ~2 min. Config gets a `program_version` field.
`create_raid` refuses if the client/program versions mismatch, and the deploy script waits for the
rollup to report the new version.

### D8. Devnet payer
Spikes used the existing Solana CLI devnet wallet as fee payer (devnet test SOL only). For Phase 1 we'll
generate a dedicated Dead Drop devnet deploy key outside the repo (`~/.config/solana/deaddrop-devnet.json`),
and you fund it from the faucet. No keys in git.

### D9. Unity version
**Unity 6000.3.29f1 (Unity 6.3 LTS)**, URP 2D template, Android (SDK/NDK/OpenJDK) + WebGL modules, created
with the Unity CLI (`unity projects create --template 2d --no-cloud`). Why: the brief asks for the LTS the
Solana Unity SDK builds on Android. The SDK documents "2021.3 LTS or later", and 2022.3 isn't offered by
the CLI any more, so we use the newest LTS. Fallback: 6000.0 LTS if Android/Gradle breaks (spike 4 decides).
Solana Unity SDK pinned to `main` @ `bd0d30f` (1.3.0, includes Mobile Wallet Adapter v2 for Seeker; last
tag v1.2.9 lacks it). Not linked to Unity Cloud: identity is a device guest profile + Solana wallet, and
no Unity paid services are used. Packages added: Solana SDK, Cinemachine 3.1.7; Pipeline (agent control) came with create.

### D10. Phase 1 choices
- **Crates live inside the Raid account** (`Raid.crates`, positions + opened flag), not separate Crate PDAs. Contents are in the private `RaidSecret`. Fewer accounts to delegate.
- **Two VRF draws**: public on Solana at lock (spawns, crate spots, exits, storm, loot item list), private inside the TEE (which item is in which crate). Secret is committed at end_raid, so every crate is verifiable afterwards.
- **Storm shrinks toward one of the 3 open exits** (picked by VRF). Without this the storm often swallowed every exit before 1:30 and nobody could extract (found by the property test).
- **Pouches**: 2 per player, pre-created at join (accounts can't be created inside the rollup). A dead player's Bag *is* their pouch where they fell. You can only add to a pouch you're standing next to (stops carrying unlimited loot in a pouch the Collector can't see).
- **Movement**: inputs request a displacement; a per-player bank of elapsed raid ticks (max 6) caps speed. Hitscan: the client names a target, and the program checks it against the target's position at the fire tick (8-sample history), with 60 cm tolerance plus range and line of sight.
- **Collector lunge** (PRD doesn't give numbers): after the 2 s lock-on it lunges at 9 m/s for 0.75 s. Wakes at the centre hotspot.
- **tick is rate-limited by slot** (≥4 slots apart), so nobody can speed up a raid by spamming it.
- **Free Play pays test tokens**: 100 from the vault reserve per raid. With no pool it falls back to points.
- **Property tests run natively in Rust** (`programs/dead_drop_game/tests/`) against the same `sim` functions the program calls. 10,000 raids take ~34 s. Top-level `tests/` will hold the TS devnet tests.
- **Size**: `opt-level = "z"`. Game program 853 KB, vault 328 KB.

### D11. Devnet findings (Phase 1, 22 Nov)
- Five full raids ran on devnet end to end (records in `docs/raids/`). Crank tick measured 19.84–20.11 Hz. Lobby to live takes 10–24 s (two VRF round trips + delegation). Undelegate + settle takes 7–11 s after the raid ends, against the PRD's 10 s payout target.
- **The Collector caught every target in Free Play test raids** (bots and scripted players). Changes (deployed 22 Nov, verified in raid 5):
  1. It can only catch during its Lunge, i.e. after the full 2 s lock-on warning. Before this, waking next to a player killed them instantly.
  2. During lock-on it closes in but doesn't step onto the target.
  Further tuning (speed, lunge) waits for human playtests. The PRD signal is over 60% of targets dying = too strong.
- **Session key can read its own bag.** `join_raid` now takes the session pubkey and `setup_privacy` adds it as a bag member, so the client reads the private bag without a second wallet prompt. Permission rent is prefunded for 2 members. Deployed and verified in raid 5: the session key reads its own bag, an outsider gets nothing.
- Upgrading the 854 KB game program needs ~4.4 SOL of buffer rent at once (refunded after). If the binary grows, run `solana program extend` first (I added 20 KB of headroom).

### D12. 3D, third-person, stylised semi-realistic (your call, 22 Nov; changes the PRD non-goal "No 3D")
- **3D with a third-person camera like Free Fire**: over the shoulder, two-thumb controls (left stick move/sprint, right side aim + fire). Aim assist is the PRD's 5° cone.
- **The onchain game does not change.** The map stays a flat 64×64 m floor (one storey). Walls become 3 m high meshes generated from `warehouse.json`. Movement, line of sight and shots are checked on the ground plane exactly as now. The client sends its aim yaw as the 2D aim vector; vertical aim is cosmetic.
- **Art**: stylised semi-realistic (Free Fire-like feel), from free, licensed packs only (Unity Asset Store free packs under the Asset Store EULA, Quaternius / Kenney CC0), with URP lighting and post-processing. No Free Fire characters, names or art. Licences in `client/ASSET_LICENSES.md`. Paid packs only with your OK.
- **Performance target unchanged**: 60 fps on a mid-range Android (URP mobile quality tier), APK under 120 MB.
- Unity project recreated from the URP **3D** template (was URP 2D).
- Third-person makes the minimap and audio carry more information: the Collector's heartbeat, its direction marker and the storm edge on the minimap matter more.


### D13. Unity Free Play movement slice (22 Nov)
- The Warehouse maps chain centimetres `(x, y)` to Unity metres `(x / 100, 0, -y / 100)`. Camera collision uses the scene meshes. Movement prediction mirrors the Rust ground-plane slide and reads the move speeds and cadence from the live Raid rules.
- The pinned SDK's NativeWebSocket transport carries `accountSubscribe` for the Raid and each PlayerState on the authenticated Private ER. One HTTP snapshot after each subscription acknowledgement covers data already present at connection time. The account feed drives live state and confirmed input counters.
- The client discovers a Free Play lobby and sends the bundled join and V2 session transaction through the wallet adapter. The keeper owns lock, delegation, private VRF, crank, and settlement. The Editor has no SDK wallet adapter for its desktop platform, so raid #8 used a temporary Editor test signer and the normal Android wallet path.
- Unity must switch to WebGL before building WebGL. Building from an Android-active Editor reported an unresolved `UnityEngine.WebGLInput` reference in the pinned SDK. Target switching activates that API and the SDK's WebGL asset exporters. The SDK stays pinned.


### D14. Wizard presentation and Ward rules (22 Nov)
- The firing slots keep the same range, rate, and damage and are displayed as **Spark Wand**, **Scatter Wand**, and **Beam Staff**. **Flash** is the spell name for the existing flashbang utility. Hidden bags, VRF, and Collector logic remain the raid's primary MagicBlock mechanics.
- Approved Ward design: one charge per raid, valid for six seconds or one incoming damage event. It absorbs one player cast or one storm damage event, including all damage from a single Scatter volley. It does not stop a Collector catch. A successful extraction may unlock cosmetics only.
- The Unity practice scene presents the six-second, one-use Ward. Live damage blocking still needs authoritative player state, a compatible rollout for existing devnet accounts, and tests. Win cosmetic unlocks are pending. Veil is deferred and the Revealing Charm is outside this pass.


### D15. Moonroot Grove (22 Nov)
- The Moonroot Grove environment replaces the Warehouse visuals on its existing 64×64 raid grid. The two blocked cover blocks at x=24–25, rows 29–30 and 34–35, are the hollow tree's buttresses. Rows 31–33 remain open through the lit chamber. The tree roof provides camera collision above the playable floor.
- The forest changes presentation only. The onchain map, cover and door states, spawns, cache slots, exits, and damage rules use their existing data. The practice start is placed west of the hollow so players can find the chamber immediately.

### D16. Original spells and the Veil Scholar (22 Nov)
- **Not used:** Harry Potter names, film audio or Hogwarts look. You asked for "Expecto Patronum / Stupify / Avada Kedavra" with film clips (the MP3 metadata shows Zedge downloads; one is titled "Voldemort_Harry") and a Hogwarts uniform. Those are Warner Bros./Wizarding World IP and copyrighted recordings. A hackathon entry is still public (video, WebGL, repo), most submission terms require rights to all content, and the brief bans existing IP. So: original names, voices and uniform, same three roles.
- **Spells (protocol slots unchanged):**
  - **Torpora** (slot 0, starting spell, pistol stats): crimson stunning bolt.
  - **Mortis Verbum** (slot 1, crate spell, shotgun stats): emerald death curse, devastating up close.
  - **Custos Lucis** (Ward ability / onchain Flashbang item): silver guardian of moon-moths that drives the Collector back.
  - Slot 2 (rifle, "Lux Hasta") never drops in R0 (`extra_chance_pct` rifle = 0) and is hidden from the spell bar.
- **Voices:** your own ElevenLabs clips of the three incantations. Use a stock or designed voice, never an imitation of a real actor. Drop them in `client/Assets/DeadDrop/Data/Spells/Voice/` as `Torpora`, `MortisVerbum`, `CustosLucis` (`.mp3`/`.wav`/`.ogg`). The scene generator wires them in; they play on top of the synthesized cast sound. Note the ElevenLabs plan licence (free = non-commercial with attribution) in `client/ASSET_LICENSES.md`.
- **Character: the Veil Scholar**, a Veil Academy student in a midnight + silver uniform: white shirt, charcoal V-neck, striped tie, open midnight robe with silver trim and bell sleeves, silver-lined hood, original moon crest, wand.
  - Body, face, eyes and hair: Quaternius Universal Base Characters (CC0, free Standard pack: Superhero male, light skin, Simple Parted hair).
  - Animations: Quaternius Universal Animation Library (CC0), retargeted in Blender by baking world-space rotations (the two rigs differ in some rest orientations).
  - Built by `tools/art/veil_scholar.py`; 19,041 triangles.
  - The real `Spell_Simple_Shoot` cast animation plays on an upper-body layer. The body turns toward movement (no strafe clips in the free pack) and snaps to aim while casting.
- **Not yet:** a younger "Teen" body (only in the paid Source pack; I'd ask first), a female Scholar, and cloth simulation.

### D17. Phase 3 game feel (22 Nov)
- **Everything is driven by onchain state, not local guesses.** Hit markers and damage numbers fire when a Warden's vitality drops *and* their `last_hit_by` is my index. Damage flash, haptics and kill-cam fire from my own state (`last_damage_tick`, `death_cause`). No client-side hit prediction in R0, so feedback arrives one rollup round trip after the cast (~80–150 ms from the Mac).
- **Red screen edge** (procedural vignette, no texture asset) flashes on damage and pulses for as long as the Collector is in lock-on or lunge on me; lock-on also fires a 400 ms vibration.
- **Haptics:** Android vibrator via JNI (amplitude-free `vibrate(ms)`, `Handheld.Vibrate` fallback); WebGL `navigator.vibrate` (Android Chrome only; iOS Safari and desktop ignore it). Not felt on a real device yet.
- **Footsteps:** walking ≈ 4 m audible radius, sprinting ≈ 20 m (PRD), spatialised for other Wardens.
- **Extraction ring:** fills over the onchain extract time (`Rules.extract_ticks`, 5 s) for every Warden standing in an exit.
- **Kill-cam:** 3 s, the camera swings to the killer (Warden, Collector) or orbits the body for storm deaths. Then the results screen: outcome, time alive, eliminations, relics opened, what was extracted (test tokens are paid at settlement), **RAID AGAIN** (one more wallet approval) and **VIEW RAID RECORD** (Solana Explorer, devnet).
- **Sounds:** footstep, hit tick, elimination chime and hurt thump are synthesized at runtime (`RaidFeel.cs`), so there is no new third-party audio.

### D18. Phase 4: bots, private lobbies, spectating (22 Nov)
- **One host process, `tools/keeper/host.ts`,** replaces `keeper/unity.ts` as the thing you leave running. Free Play: one open lobby at a time; 15 s after the first Warden joins (`Rules.bot_fill_s`), empty seats fill with bots, the raid runs, settles, and the next lobby opens. Bot joins go out in parallel.
- **Bots** run on our side (the host) and send inputs through the same program as players (PRD F17). Three skill levels by seat: rookie (7 m sight, slow casts, ±18° aim error), regular (10 m, ±8°), veteran (13 m, fast casts, ±2°). Aim error is real: the program resolves the cast against the aim vector, so bad aim misses. The program already forbids bots outside Free Play and never pays a bot.
- **Private lobbies are hosted from the host script, not from the app.** The host sets seats (2–8; the program cap is 8, not the PRD's 16), Collector on/off and storm speed (25–400%). It prints the join code (the raid number), a join link, a big-screen link and a terminal QR. The raid starts when full or when the host presses Enter with at least 2 Wardens. Reason: starting a raid means VRF, delegation, private-bag setup, the crank and settlement, which are keeper jobs. An in-app host button would only ask the keeper to do the same. Aim-assist toggle and host prizes are not wired yet.
- **Joining:** PLAY FREE RAID (newest open Free Play lobby), JOIN CODE (any open lobby by number), WATCH RAID (code, or empty for the newest live raid). WebGL links: `?raid=N` fills in the code (the wallet still needs a tap); `?watch=N` starts spectating at once. Android deep links are read by the same code, but no intent filter is registered yet, so QR codes open the WebGL page.
- **Spectating:** dead Wardens get the 3 s kill-cam and then follow whoever got them. Extracted Wardens see results first, with a SPECTATE button. Controls: PREV / NEXT / OVERVIEW / LEAVE (←/→, O, Esc). Outside watchers use a throwaway key only for the rollup auth token, so they read only public accounts and never a bag (no hidden-info leak, PRD F18). The overview hides everything above head height and the fog.
- **Lobby time:** first join → bots in: 15–17 s. First join → raid live: 31–34 s, because lock VRF + delegation + private setup take ~15 s. The PRD says "Free Play starts within 20 s". We meet that for seat filling, not for being in the raid. Pre-warming (locking a full bot lobby ahead of time) is a later optimisation.

