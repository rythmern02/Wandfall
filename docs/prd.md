# Dead Drop — Product Requirements (PRD) v0.1

> Text extracted from the PDF export (Nov 21, 2026) with `pdftotext -layout`. Tables keep their column layout. The PDF is the original; diagrams are described in captions only.

```text

v0.1
  ​Nov 21, 2026 · ​@Swarna Nagrani

Overview
Dead Drop is a mobile extraction battle royale on Solana. Players loot crates of real assets,
keep their bags hidden, dodge the Collector and fight their way out. This PRD covers
everything needed to build it, from the first hackathon build to real-loot raids. The vision
and business case are in the Dead Drop whitepaper, so this doc covers only what to build
and how it behaves.

Goals
   1. Build a raid that's fun with 2 real players plus bots, on a mid-range Android phone.
   2. Make every core action run onchain through MagicBlock: movement, shots, crates,
      bags, the Collector and extraction.
   3. Ship one Unity codebase as a Seeker APK and a WebGL link.
   4. Keep real money switched off until the legal and safety gates in this doc are met.

Non-goals (for now)
       No token.
       No 3D, no open world, no more than one map before launch.
       No crafting, base building or trading between players inside the game.
       No real-money spectator betting, ever. Calls use points.
       No NFT minting as a feature. Skins can live onchain, but they're not the product.

Success metrics

  Stage                       Metric                                       Target

  Blitz MVP                   A full raid runs end to end on devnet with   Yes or no
                              2 phones

  Blitz MVP                   Input to on-screen response                  Under 100 ms at the 90th
                                                                           percentile

  Event                       Players who start a second raid without      50% or more
  playtests                   being asked

Dead Drop: Product Requirements (PRD) v0.1

  Stage                       Metric                                        Target

  Seeker beta                 Testers back on day 7                         35% or more

  Launch                      Scheduled raids that fill to 8+ players       90%

  Real loot                   Disputes over payouts                         Zero unresolved

The numbers are targets we'll check, not forecasts.

Players
The game is built for the first two players below. The other three can't be ignored.

  Persona                    Who they are                What they want              What would make
                                                                                     them quit

  The Seeker                 Crypto-native, has a        A quick, fair game          Slow wallet popups, a
  owner                      Seeker, tries new           where winning actually      game that feels
                             dApps for rewards           pays                        rigged, empty lobbies

  The mobile                 Plays Free Fire or PUBG     Tight controls, a quick     Any crypto word on
  shooter fan                Mobile, has never used      match, something to         the first screen, laggy
                             a wallet                    show off                    shots

  The streamer               Streams crypto or           Moments that make           Dead air, no hook for
                             mobile games                chat explode, ways for      chat
                                                         viewers to join in

  The watcher                Watches streams or          Picking who survives,       Calls that feel random,
                             the in-app raid view        winning bragging            nothing to do
                                                         rights                      between raids

  The event                  At a Web3Spell Labs         A 4-minute game on          Long setup, sign-up
  player                     event, playing on a         the big screen with         walls
                             borrowed or own             friends
                             phone

Design rule from this: the first 60 seconds never mention wallets, tokens or chains. A new
player taps Play, drops into Free Play against bots, and only sees wallet steps when they
choose real-loot raids.

Releases and scope
Each release adds one layer. Nothing in a later column gets built early.

Dead Drop: Product Requirements (PRD) v0.1

  Feature                         R0: Blitz MVP      R1: Seeker beta     R2: Seeker       R3: Real loot
                                  (devnet)                               launch

  Map                             1 (Warehouse)      1                   1 plus Night     2
                                                                         variant

  Players per raid                2 to 8             4 to 12             8 to 16          8 to 16

  Movement,                       Yes                Yes                 Yes              Yes
  shooting, crates

  Hidden bags                     Yes                Yes                 Yes              Yes
  (Private Rollup)

  The Collector                   Yes, 1 behaviour   Tuned               Tuned, plus      Same
                                  set                                    Night mode

  Storm and 3                     Yes                Yes                 Yes              Yes
  exits

  Weapons                         Pistol, shotgun    Plus rifle          All 3            All 3

  Flashbang,                      Flashbang only     Both                Both             Both
  doors

  Bots                            Yes, Free Play     Yes, Free Play      Yes, Free Play   Never in real-
                                                                                          loot raids

  Spectator view                  Basic camera       Plus sealed calls   Full             Full

  Duos and revive                 No                 No                  Yes              Yes

  Season Pass,                    No                 3 test skins        Season 1         Yes
  skins

  Leaderboards                    No                 Yes                 Yes              Yes
  (SOAR)

  Private lobbies                 Yes, for judging   Yes                 Yes              Yes
                                  and demos

  Loot                            Test tokens on     Points only         Points only      USDC first,
                                  devnet                                                  then stocks
                                                                                          and cards
                                                                                          where cleared

  Wallet                          Session keys       Mobile Wallet       Same             Same plus ID
                                  plus devnet        Adapter on                           and location
                                  airdrop            Seeker, email                        checks
                                                     wallet elsewhere

Dead Drop: Product Requirements (PRD) v0.1

  Feature                         R0: Blitz MVP     R1: Seeker beta      R2: Seeker         R3: Real loot
                                  (devnet)                               launch

  Platforms                       Seeker APK,       Seeker APK,          Plus Google        Seeker and
                                  WebGL             WebGL                Play and the       web only
                                                                         App Store
                                                                         (Free Play
                                                                         only)

R0 has to be done before anything else. If R0 isn't fun in playtests, we change the game
before going on to R1.

Raid rules
These are the starting values. Every number lives in one onchain config account, so we
can tune without redeploying.

Timing

  Event                        Time                                   Notes

  Lobby lock                   When full, or 30 s after the           Minimum is 2 in R0, 8 in real-loot
                               minimum player count joins             raids

  Drop                         0:00                                   Spawn at random edge points,
                                                                      picked by VRF

  First storm                  0:45                                   Then every 45 s
  shrink

  Collector                    1:00                                   Locks on to the richest bag
  wakes

  Exits open                   1:30                                   3 exits, positions picked by VRF
                                                                      from 6 candidates

  Raid ends                    4:00                                   Anyone still inside loses their bag

Map (Warehouse)
       64 × 64 m, top-down, 1 tile = 1 m.
       6 rooms joined by corridors, 10 doors, 3 loot hotspots in the middle.
       Crates per raid: number of players × 1.25, rounded up, placed by VRF from 30 spawn
       points.

Dead Drop: Product Requirements (PRD) v0.1

Player

  Stat                           Value

  Health                         100

  Armour                         0 at spawn, up to 50 from crates

  Walk speed                     4 m/s, silent

  Sprint speed                   6 m/s, makes noise the Collector and players can
                                 hear (20 m radius)

  Bag size                       6 slots

  Opening a crate                2 s, cancelled if you take damage

  Extracting                     5 s standing in the exit, cancelled if you take
                                 damage

Weapons

 Weapon         Damage              Fire rate Range Magazine Reload Where it comes from

 Pistol         20                  3 per s   12 m   12        1.2 s    Everyone spawns with one

 Shotgun 8 pellets × 9 1 per s                6m     4         2.5 s    Crates

 Rifle          15                  8 per s   18 m   24        2.0 s    Crates, rarer

Ammo is unlimited, with magazine and reload limits. Shots are hitscan, checked onchain
against positions (see Onchain design).

Storm
       Starts as a circle covering the whole map. Each shrink cuts the radius by 25% toward a
       centre picked by VRF.
       Damage outside the storm: 5 per s, plus 5 per s for each shrink after the first.

Items

  Item                      Effect                                                      Spawn

  Flashbang                 Stuns the Collector for 3 s, or blinds players within       1 in 6 crates
                            6 m for 2 s

  Armour plate              +25 armour, up to 50                                        1 in 5 crates

Dead Drop: Product Requirements (PRD) v0.1

  Item                      Effect                                               Spawn

  Medkit                    +40 health over 3 s, can't move fast while healing   1 in 5 crates

These use the same bag slots as loot, so carrying a flashbang means carrying less loot.
That trade-off is on purpose.

Death
       Solo: at 0 health you're out. Your whole bag drops as one pouch where you fell.
       Duos (R2): you're downed for 10 s. A teammate can revive you with a 3 s channel. If
       not, you're out.
       Caught by the Collector: you're out instantly, and the pouch drops.
       No respawns.

Feature specs
Each feature says what it does, the rules, and when it counts as done. The release tag (R0
to R3) says when it ships.

F1. First launch and onboarding (R0)
       The app opens straight to a Play button. No login wall.
       First tap: a 45-second guided raid against 3 bots teaches moving, shooting, opening a
       crate and extracting. Can be skipped.
       A guest profile is created on the device. A wallet is only created or connected when
       the player chooses something that needs one (real-loot raid, saving progress across
       devices, buying a skin).
       Seeker: connect through Mobile Wallet Adapter, Seed Vault signs.
       Other devices: embedded email wallet (R1).
       Done when: a new player is in their first raid within 20 seconds of opening the app.

F2. Session keys (R0)
       At raid start the player signs once to create a session key, scoped to the Dead Drop
       program and to this raid, expiring at raid end plus 60 s.
       Every move, shot and crate action during the raid is signed by the session key, not the
       wallet. No popups mid-raid.
       The session key can never move funds out of the player's wallet. Payouts go to the
       main wallet.

Dead Drop: Product Requirements (PRD) v0.1

       Done when: a full raid needs exactly one wallet approval.

F3. Lobby and matchmaking (R0)
       Queues: Free Play, Raid (R3), Duos (R2), Scheduled raid (R2), Private lobby.
       Free Play fills empty seats with bots after 15 s of waiting.
       Real-loot raids never add bots. They start at 8 players or are cancelled after 120 s, with
       the entry refunded automatically.
       Lobby screen shows: players joined, the countdown, entry fee and loot pool (real-loot
       raids only), and the map.
       Done when: Free Play starts within 20 s at any player count.

F4. Controls (R0)
       Left thumb: virtual joystick to move. Pushing past 80% of its range sprints.
       Right thumb: aim stick. Release or hold to fire, with light aim assist (5° cone, off in
       Private lobbies if the host wants).
       Buttons: Interact (open crate, door, extract), Use item, Reload, Swap weapon.
       Haptics on hit, on taking damage, and a strong pulse when the Collector locks on to
       you.
       Controller support on Seeker and WebGL is a nice-to-have (R2).
       Done when: a first-time tester can open a crate and shoot a bot without being told
       how.

F5. Combat (R0)
       Rules and weapon stats are in Raid rules.
       The client shows hits right away (prediction). The rollup confirms or rejects each one
       within one tick. A rejected hit undoes the damage number quietly.
       Kill feed shows name, weapon and whether a bag dropped. It never shows the bag's
       value.
       Done when: in a 2-phone test, both players agree on who won every duel.

F6. Crates and loot (R0)
       Crates are placed by VRF at raid start. Contents are hidden until opened.
       Opening takes 2 s and makes noise. When it finishes, the VRF result for that crate is
       revealed to the opener only.
       Loot goes into the bag if there's a free slot. If the bag is full, the player picks what to
       drop.

Dead Drop: Product Requirements (PRD) v0.1

       Loot items show tier, name and value to their owner. Other players see nothing.
       Done when: every crate's result can be checked against the VRF proof after the raid.

F7. Hidden bags (R0)
       Bag contents live in the Private Ephemeral Rollup. Only the owner's client and the
       game program can read them.
       Other players and spectators can see that you carry something (bag icon), never what
       or how much.
       When a bag drops, its contents stay hidden until someone picks the pouch up.
       At extraction or raid end, the bag is settled to Solana and becomes public in the raid
       record.
       Done when: an outside tool reading the chain during a raid can't learn any bag's
       contents.

F8. The Collector (R0)
       Full behaviour spec in Collector AI.
       Always visible on the map once awake. A pulsing ring and a heartbeat sound grow as it
       gets closer to you.
       The player it's hunting sees a red edge on their screen and a lock-on warning 2 s
       before it commits.
       Done when: in playtests, the hunted player can escape it at least sometimes by using
       doors, flashbangs or dropping loot.

F9. Storm (R0)
       Rules are in Raid rules. The next circle is shown 10 s before each shrink.
       Done when: storm damage matches the config in every test.

F10. Extraction (R0)
       Exits are marked on the map once open.
       Standing in an exit starts a 5 s ring timer, visible to everyone nearby. Damage cancels
       it.
       On success: the player leaves the map, the bag is committed, and the payout appears
       as pending until the raid settles (see Onchain design).
       Done when: extracted loot shows in the wallet within 10 s of the raid ending.

Dead Drop: Product Requirements (PRD) v0.1

F11. Death and the pouch (R0)
       At death: a short kill-cam (3 s) shows who got you, then the player becomes a
       spectator.
       The pouch can be picked up by anyone and goes into their bag (they choose which
       items if their bag is full).
       Done when: loot is never lost or duplicated across 1,000 simulated raids.

F12. Spectating and sealed calls (R0 basic view, R1 calls)
       Dead players and outside watchers can follow any living player or use the overview
       camera.
       Calls (R1): pick 1 of 4 questions per raid, such as "who extracts with the most?". Calls
       lock at 2:00.
       Calls are sealed in the Private Rollup and revealed together at raid end.
       Calls use Intel points only. Correct calls earn Intel and season points.
       Done when: nobody, us included, can see others' calls before the reveal.

F13. Post-raid screen (R0)
       Shows: survived or not, time alive, kills, crates opened, what you extracted with, and
       the total value if it was a real-loot raid.
       Buttons: Raid again, Share clip, View raid record (onchain link).
       The share card has the map, your path, and the best moment (a Collector escape, a
       last-second extract, a big pouch grab).

F14. Progression (R1)
       Raid XP from: time survived, crates opened, extracting, Collector escapes. No XP for
       kills alone, so there's no reward for camping.
       Levels unlock cosmetic rewards only.
       Season: 8 weeks, a ranked ladder from Rookie to Legend, based on how much value
       players extract over the season.

F15. Store and Season Pass (R1 test, R2 live)
       Skins for characters, weapons, bags and extraction effects. Cosmetic only, ever.
       Season Pass at $4.99, with a free track and a paid track.
       Prices are shown in local currency. On Seeker and web you pay in USDC. In the store
       apps you pay through store billing, and real-loot raids aren't available there.

Dead Drop: Product Requirements (PRD) v0.1

F16. Leaderboards (R1)
       Built on SOAR: most value extracted, most Collector escapes, best call streak.
       Weekly and season boards. Friends board once friends are added (R2).

F17. Bots (R0)
       Free Play only. They're marked with a bot tag over their head.
       Three skill levels. A bot's bag holds point-value loot only.
       Bots run on our servers but submit their moves through the same program as players,
       so they follow the same rules.

F18. Private lobbies (R0)
       The host sets players (2 to 16), map, storm speed, Collector on or off, aim assist, and a
       host-funded prize (R3).
       Join by link or QR code, made for events and streams.
       A spectator mode for the big screen at events shows all players with no hidden-info
       leak (bags stay hidden).

F19. Night map (R2)
       Same Warehouse layout, dark, with a 70° flashlight cone.
       The Collector is 10% faster and only makes sound within 15 m.
       Opt-in, with a content warning on first play.

F20. Settings and accessibility (R1)
       Left-handed layout, button size, colour-blind modes for tiers and team colours,
       captions for audio cues ("Collector close, left").
       Sound, music and haptics sliders, and a graphics quality toggle.
       Spend limits, cool-off breaks and self-exclusion (R3).

Screens and flows
The raid is the product. Every other screen gets out of its way.

Dead Drop: Product Requirements (PRD) v0.1

screen map · 8 screens

The wallet screen only appears when a player picks a paid raid. Free Play never asks for it.

Screen list

  Screen                                     Must show                                                Release

  Home                                       Play button, mode picker (Free Play, Raid, Duos,         R0
                                             Scheduled), next scheduled raid countdown,
                                             season level

  Tutorial raid                              Guided prompts: move, shoot, open crate, extract         R0

  Lobby                                      Players joined, countdown, map, entry and pool           R0
                                             (paid raids), Leave button

  Raid HUD                                   Joystick, aim stick, health and armour, ammo, bag        R0
                                             (6 slots), minimap with storm and exits, timer, kill
                                             feed, Collector warning

  Bag view                                   Items, tiers, values (owner only), drop buttons          R0

  Extraction                                 5 s ring timer, "Extracted" banner                       R0

  Death and kill-cam                         3 s replay, who got you, what dropped (your view         R0
                                             only)

  Spectate                                   Follow a player or overview, calls panel (R1), alive     R0 / R1
                                             count

  Results                                    Survived or not, loot extracted, XP, raid record link,   R0
                                             Share, Raid again

Dead Drop: Product Requirements (PRD) v0.1

  Screen                                     Must show                                              Release

  Wallet                                     Connect (Mobile Wallet Adapter or email), balance,     R1
                                             payouts history

  Profile and season                         Level, rank, stats, owned skins                        R1

  Store and Season Pass                      Skins, pass tracks, prices                             R1 / R2

  Leaderboards                               Weekly and season boards (SOAR)                        R1

  Private lobby host                         Rules, invite link and QR, big-screen mode             R0

  Settings                                   Controls, audio, graphics, accessibility, limits       R1

  Region and age gate                        Shown before a player's first paid raid, with ID and   R3
                                             location checks

HUD layout rules
       Raids are landscape only, with both thumbs in use. Menus work in either orientation.
       Nothing important sits in the top-centre 15% (notches and punch-hole cameras).
       Your bag value shows only in the bag view. Stream mode hides it completely, so
       viewers can't leak it to rivals.

Onchain design
The money lives on Solana the whole time. Only the raid state moves to the rollup, and
only for the 4 minutes of the raid.

raid lifecycle · Solana and MagicBlock rollups

Dead Drop: Product Requirements (PRD) v0.1

Accounts are delegated to the rollup at lock, updated there at full speed, and committed
back to Solana as each player extracts and when the raid ends.

The flow follows MagicBlock's documented pattern: create accounts on Solana, delegate
them to the rollup, run transactions there, then commit and undelegate. The Rust SDK and
Anchor quickstart covers delegation, commit and undelegation, and the Magic Router
SDK sends each transaction to the right place automatically.

Programs

  Program                                      Job

   dead_drop_game (Anchor)                     Raids, players, inputs, combat, crates, bags, storm,
                                               extraction, settlement

   dead_drop_vault (Anchor)                    Entry escrow, the loot vault, payouts, house and
                                               season splits. Kept small so it's easy to audit

  MagicBlock delegation program                Moves accounts into and out of the rollup
                                               (provided by MagicBlock)

  MagicBlock VRF                               Randomness for spawns, crates, exits and the
                                               storm centre

  Session keys program                         Temporary in-raid signers

  SOAR                                         Leaderboards and achievements (R1)

Accounts (PDAs)

  Account                 Seeds                Holds                               Lives on

  Config                   config              All tunable numbers from Raid       Solana
                                               rules, version, pause flag

  Raid                     raid , raid_id      Mode, state, tick, timers, storm    Solana, then rollup
                                               circle, exits, Collector position   during the raid
                                               and target

  PlayerState              player , raid_id,   Position, health, armour,           Rollup during the raid
                          wallet               weapon, ammo, alive or
                                               extracted, last input counter

  Bag                      bag , raid_id,      Up to 6 item slots                  Private Rollup during
                          wallet                                                   the raid

Dead Drop: Product Requirements (PRD) v0.1

  Account                 Seeds               Holds                                   Lives on

  Crate                    crate , raid_id,   Position, opened flag, VRF              Rollup
                          index               result reference

  Pouch                    pouch , raid_id,   Dropped bag contents                    Private Rollup
                          index

  LootPool                 pool , raid_id     Item list and total value, fixed at     Solana (never
                                              lock                                    delegated)

  Escrow                   escrow , raid_id   Entry fees                              Solana (never
                                                                                      delegated)

  Calls                    calls , raid_id    Sealed spectator calls                  Private Rollup

  Profile                  profile , wallet   XP, level, season stats, owned          Solana
                                              skins

Accounts that hold money (LootPool, Escrow, the vault) are never delegated. The rollup
decides who extracted what. Solana moves the money.

Instructions

  Instruction                                 Where                    What it does

   init_config / update_config                Solana, multisig         Sets the tunable numbers

   create_raid                                Solana                   Opens a lobby for a mode and entry
                                                                       level

   join_raid                                  Solana                   Pays entry into escrow, creates
                                                                       PlayerState and Bag, registers the
                                                                       session key

   leave_lobby                                Solana                   Refund before lock

   lock_raid                                  Solana                   Splits escrow, fixes the loot pool,
                                                                       requests VRF

   vrf_callback                               Solana                   Places spawns, crates, exits and the
                                                                       storm centre

   delegate_raid                              Solana to rollup         Delegates Raid, PlayerStates and
                                                                       Crates to the rollup, and Bags and
                                                                       Calls to the Private Rollup

Dead Drop: Product Requirements (PRD) v0.1

  Instruction                                Where                What it does

   input                                     Rollup               Applies one input frame: move, aim,
                                                                  fire, interact, use item

   tick                                      Rollup (crank)       Advances storm, Collector and
                                                                  timers

   open_crate / pickup_pouch /               Rollup and Private   Moves items between crates,
   drop_item                                 Rollup               pouches and bags

   extract                                   Rollup               Marks the player out and commits
                                                                  their bag

   make_call                                 Private Rollup       Stores a sealed spectator call

   end_raid                                  Rollup to Solana     Final commit and undelegation of all
                                                                  accounts

   settle                                    Solana               Pays extracted bags from the vault,
                                                                  rolls unclaimed loot into the next
                                                                  pool, writes the raid record

Settlement rules
        settle can only run after end_raid has committed and undelegated every raid
       account.
       If settlement fails, anyone can retry it. Funds never stay stuck with a single admin.
       Each raid writes a public record: VRF proofs, each player's final bag (now public), kill
       log, Collector path.

Client design (Unity)
The client draws, predicts and sends inputs. The rollup decides what's true. The client
never decides a hit, a crate result or a payout on its own.

Stack
       Unity LTS, picked to match the version the current Solana Unity SDK sample builds on
       Android. Check this on day one, because older Unity versions have had Android build
       problems.
       URP 2D renderer, sprite atlases, 2D lights for the Night map.
       Solana Unity SDK for wallets (Mobile Wallet Adapter on Android), RPC and
       transactions.

Dead Drop: Product Requirements (PRD) v0.1

       Anchor client code generated from the program IDL.
       Builds: Android APK (Seeker dApp Store), WebGL (judges and web), and Android and
       iOS store builds in R2 (Free Play only).

Modules

  Module               Job

  Boot                 Loads config, picks devnet or mainnet, checks the
                       build version against the onchain config

  Account              Guest profile, wallet connect, session key creation

  Lobby                Queues, matchmaking calls, lobby UI

  RaidNet              Sends inputs as rollup transactions, subscribes to
                       raid accounts, buffers snapshots

  Sim                  Local prediction of the player's own movement and
                       shots, and interpolation of everyone else

  Combat               Weapons, hit effects, kill feed

  Loot                 Crate interaction, bag UI, reading the private bag
                       through the authorised channel

  Collector            Draws the monster from its onchain state, plus
                       warnings, sound and haptics

  Spectate             Cameras, calls UI

  Results              Post-raid, share cards, raid record link

  Meta                 Progression, store, season, leaderboards (SOAR)

  Telemetry            Analytics events and crash reports

Netcode
   1. Inputs, not positions. The client sends input frames (move direction, aim, fire,
      interact) at 20 per second. Each frame is one rollup transaction signed by the session
       key, routed through the Magic Router.
   2. The rollup simulates. The game program applies inputs to the raid state on each tick
       (speed caps, walls, hits, storm).
   3. Own player is predicted. The client moves you instantly, then gently corrects you if
       the confirmed state disagrees by more than 0.3 m.

Dead Drop: Product Requirements (PRD) v0.1

   4. Other players are shown 100 ms behind, smoothed between the last two confirmed
       snapshots.
   5. Hits are confirmed onchain. The program checks the shot against positions from the
       tick it was fired, with a small tolerance for latency.
   6. If the connection drops for more than 3 s, your character stands still where it is (and
       can be shot). Reconnecting resumes the raid if it's still running.

The 20-per-second rate and the 100 ms delay are starting points. The first thing to test is
how many transactions per second a single raid can push through one rollup session with
8 players (see Risks to test first).

WebGL notes
       No threads in WebGL. Keep RPC calls async and on the main loop.
       Wallet on web: browser wallet adapter. Session keys work the same way.

Budgets
       APK under 150 MB, first load under 10 s on a mid-range Android.
       60 fps target, 30 fps floor on budget phones (Low quality setting).

Collector AI
The Collector is simple on purpose. Players should be able to learn it, predict it and
outplay it, the way you learn a boss's pattern.

Collector behaviour · 6 states

It only ever chases one player. A flashbang freezes it, then it picks the hunt back up on the
same target.

Dead Drop: Product Requirements (PRD) v0.1

Rules

  Rule                              Value

  Wakes                             1:00 into the raid

  Target                            The player with the highest total bag value

  Switching targets                 Checks every 3 s. Only switches if the new richest
                                    bag is at least 10% richer (stops it flip-flopping
                                    between two players)

  No loot anywhere                  Goes after the nearest sprint noise instead

  Speed                             4.5 m/s: faster than walking (4), slower than
                                    sprinting (6). Sprinting gets you away but makes
                                    noise

  Gets faster                       +5% after each storm shrink

  Path                              Finds a path around walls on the map grid. Never
                                    through walls

  Doors                             A closed door holds it for 1.5 s while it breaks
                                    through. The door stays broken

  Lock-on                           Within 8 m of its target: the target gets a 2 s
                                    warning, then the Collector lunges

  Catch                             Touching the target (1 m) means the target is out
                                    instantly, and their pouch drops

  Flashbang                         3 s stun. After a stun it can't be stunned again for 6
                                    s

  Exits                             Stops at the edge of an exit while someone is
                                    extracting. Reaching the exit is the escape

  Other players                     Ignores everyone who isn't its target. It can't hurt
                                    them

  Night map                         +10% speed, sound only within 15 m

Onchain
       The Collector's position, state and target live in the Raid account. They advance on
       each tick .
       Picking the target means reading bag values from the Private Rollup inside the game
       program. Only the result (which player) becomes public, never the amounts.

Dead Drop: Product Requirements (PRD) v0.1

       Ties between two equal bags are broken by VRF.
       Every Collector move goes in the raid record, so anyone can replay and check it.

Tuning signals (from analytics)
       If more than 60% of Collector targets die to it, it's too strong: slow it down or add
       doors.
       If fewer than 15% die to it, it's decoration: speed it up or shorten the stun.
       The target dropping loot on purpose should happen sometimes, not every time. If it
       always happens, raise the 10% switching threshold.

Economy rules
The program can never pay out more than the raid's loot pool holds. Every rule below
follows from that.

Raid money flow (R3)
   1. Player pays the entry fee in USDC into the raid escrow when joining. A refund is
       automatic if the raid doesn't start within 120 s.
   2. At lock, the escrow splits: 85% to the loot pool, 10% to the house, 5% to the season
       pot.
   3. The loot pool is filled with items before the drop (USDC amounts, plus stock slices or
       cards where allowed). The pool's total value is fixed at this point.
   4. VRF shuffles the pool's items into crates according to the public tier table. The table
       sets the shares. The pool sets the exact items.
   5. Items move between bags during the raid. Nothing is created or destroyed.
   6. At extraction, the bag is committed. At raid end, every extracted bag is paid from the
       vault to its owner's wallet.
   7. Loot that wasn't extracted (dead players' unclaimed pouches, unopened crates, bags
       still inside at 4:00) rolls into the next raid's pool at the same entry level. The house
       never keeps it.

Tier table (starting values)

  Tier                    Share of crates    Typical value

  Common                  55%                0.2× entry

  Uncommon                27%                0.5× entry

Dead Drop: Product Requirements (PRD) v0.1

  Tier                    Share of crates    Typical value

  Rare                    12%                1.5× entry

  Epic                    5%                 4× entry

  Legendary               1%                 15× entry

Typical values are a guide. Exact values are scaled so the crates add up to the pool. For
example, 16 players at $5 means a $68 pool across 20 crates. The app shows this table
before every paid raid. Over a season, real outcomes are published next to it.

Entry levels (R3)

  Level                 Entry                    Players     Notes

  Bronze                $1                       8 to 16     Lowest stakes, for new players

  Silver                $5                       8 to 16     Main level

  Gold                  $20                      8 to 12     Needs level 10 and 20 extractions

  Scheduled             $5 plus sponsor item     Up to 16    Sponsor adds a Legendary

Anti-abuse
       Teaming in solo raids: we flag accounts that keep joining the same raids, never shoot
       each other and hand pouches back and forth. A confirmed case bans both accounts
       and holds their winnings.
       Multi-accounting: one verified person per account in R3. We check devices across
       accounts.
       Chip dumping (losing loot on purpose to a friend): pouch pickups between linked
       accounts are reviewed.
       Bots in paid raids: behaviour checks on input timing and paths. Seeker device check
       as a trust signal.
       Refund attacks: leaving a raid after lock gives no refund. Your character stays in the
       raid and can still be looted.

Store money
Skin and Season Pass revenue is separate from raid money and never touches the loot
vault.

Dead Drop: Product Requirements (PRD) v0.1

Security, anti-cheat and compliance gates
The rollup is the referee. The client is treated as untrusted, always.

Threats and answers

  Threat                                     How someone tries it     What stops it

  Speed or teleport                          Sending fake positions   The client only sends inputs. The
  hacks                                                               program applies speed caps and wall
                                                                      checks.

  Wallhacks and bag                          Reading other players'   Bags live in the Private Rollup. Positions
  peeking                                    state                    of players out of sight are only sent
                                                                      once they're visible (R2).

  Aimbots                                    Perfect aim inputs       Aim assist is capped in code. Inhuman
                                                                      timing patterns are flagged in paid
                                                                      raids.

  Rigged crates                              Us or anyone changing    VRF with public proofs, plus a loot pool
                                             loot                     fixed before the drop

  Stolen session key                         Malware on the phone     The key can only act in one raid, expires
                                                                      at raid end and can't move funds

  Program bugs                               Exploits draining the    Audit before R3, a vault cap per raid, a
                                             vault                    pause switch held by a multisig

  Collusion                                  Teaming in solo raids    See Economy rules, Anti-abuse

  Replay attacks                             Resending old inputs     Each input carries the raid tick and a
                                                                      counter, and old ones are rejected

Keys and admin
       Program upgrade authority and the config account are held by a multisig (3 of 5 by
       R3).
       The pause switch stops new raids and lets running raids finish and settle. It can never
       take player funds.
       No admin can change a raid's loot pool after lock.

Compliance gates (real-loot raids, R3)
Real-loot raids turn on per region, only after every gate is green:

Dead Drop: Product Requirements (PRD) v0.1

       Written legal opinion for the region (skill game status, prize rules)
       Separate opinion before tokenized stocks or cards go into any crate
       Age check (18+) and ID verification provider live
       Location check on every raid join (IP plus device location)
       Spend limits, cool-off and self-exclusion live
       Terms, privacy policy and odds disclosure published
       Program audit done and fixes shipped

Regions blocked by default: India, Singapore and any US state that restricts paid skill
contests. Free Play stays available everywhere the stores allow. Store builds never include
real-loot raids, because Google Play doesn't allow paid chances at real prizes without a
licence.

Privacy
       No live location sharing outside a raid. In-raid positions are game coordinates, not real-
       world GPS.
       Analytics use a random player ID, not a wallet address, unless the player links them.
       ID verification data is held by the verification provider, never by us.

Performance, analytics and QA

Performance budgets

  Measure                                       Target                           Hard limit

  Input to on-screen response (own player)      Instant (predicted)              1 frame

  Input to confirmed state                      Under 100 ms (90th percentile)   200 ms

  Frame rate, mid-range Android                 60 fps                           30 fps

  Battery, one 4-minute raid                    Under 2%                         4%

  Mobile data, one raid                         Under 3 MB                       6 MB

  Cold start to main menu                       Under 6 s                        10 s

  APK size                                      Under 120 MB                     150 MB

  Payout after raid end                         Under 10 s                       60 s

Dead Drop: Product Requirements (PRD) v0.1

Analytics events
Every event carries: random player ID, raid ID, mode, build version, device class, region.

  Event                                      Extra fields              Why we track it

  app_open                                   first_open                Funnel start

  tutorial_step                              step, time_ms             Where new players get stuck

  raid_join / raid_start /                   queue, wait_ms, players   Lobby health
  raid_cancel

  crate_open                                 tier, time_in_raid        Loot pacing

  combat_kill                                weapon, distance,         Weapon balance
                                             victim_had_bag

  collector_lock /                           method of escape          Is the Collector fair and fun?
  collector_escape / collector_kill

  extract_start / extract_success            exit_id, bag_value_tier   Extraction tension
  / extract_cancel

  death                                      cause, time_alive,        Where raids end
                                             bag_value_tier

  call_made / call_result                    question, correct         Spectator interest

  raid_again                                 after_result              The most important number:
                                                                       do they queue again?

  store_view / purchase                      item, price               Revenue

  latency_sample                             rtt_ms, confirm_ms        Netcode health

QA plan
       Program tests: every instruction tested in Anchor with TypeScript, including speed
       caps, wall checks, hit checks, bag moves, extraction and payout math. Property tests
       that simulate 10,000 raids and check no loot is created or lost.
       Rollup tests: full raids on devnet through the Ephemeral Rollup, with 2, 8 and 16
       simulated clients sending inputs at 20 per second.
       Device matrix: Seeker, one budget Android (3 GB RAM), one mid-range Android, an
       iPhone (R2), and Chrome and Safari for WebGL.
       Playtests: every two weeks at a Web3Spell Labs event or online, with a 5-question
       survey after.

Dead Drop: Product Requirements (PRD) v0.1

       Network tests: 150 ms added latency, 5% packet loss, a 3 s dropout in the middle of a
       raid.
       Before R3: an external program audit and a bug bounty.

Build order, risks and open questions

Risks to test first (before building anything else)
These can kill the design, so each gets a small test before real work starts.

       Throughput: can one raid push 8 players × 20 inputs a second (160 transactions a
       second) through one rollup session with confirmation under 100 ms? If not, drop to 10
       inputs a second and lean harder on prediction.
       Game tick: can MagicBlock's cranks run the raid tick (storm, Collector, projectiles) 10
       to 20 times a second? Cranks are documented under the rollup guides. If they can't,
       the tick moves into player input transactions (each input also advances the world).
       Private bags: can the Private Rollup hold bag state while the main raid runs on the
       regular rollup, and can the Collector logic read bag values without leaking them? If
       not, bags stay in the main rollup with hashed values, revealed at extraction.
       Unity on Android: does the Solana Unity SDK sample build and connect to Seeker's
       wallet on the chosen Unity version?
       Session keys in Unity: one approval, then signed inputs with no popups.

Build order for R0
   1. The test spikes above.
   2. Anchor programs: config, raid, player state, input handling, delegation to the rollup.
   3. Unity: movement with prediction against the rollup, two phones on one map.
   4. Shooting and hit checks.
   5. Crates with VRF, bags, pouch drops.
   6. Storm, exits, extraction, settlement on devnet.
   7. The Collector.
   8. Private bags.
   9. Bots for Free Play, private lobbies, basic spectating.
10. Polish: sound, haptics, hit effects, the post-raid screen.
11. Demo video and submission.

If time runs short, cut in reverse order: spectating, bots, then Private Rollup bags (fall
back to hashed bags). Never cut the Collector or extraction. They're the game.

Dead Drop: Product Requirements (PRD) v0.1

Open questions
       8, 12 or 16 players: which feels best on a phone?
       Should the Collector chase whoever's richest at any moment, or lock on once a bag
       passes a set value?
       Is 20 inputs a second needed, or does 10 feel the same with good prediction?
       Which tokenized stocks and card vaults can we source per region, and how fast can
       they be bought into a pool?
       Do we need our own matchmaking server, or can the lobby live fully onchain?

Glossary

  Term                                       Meaning

  Raid                                       One 4-minute match

  Bag                                        What a player carries. Hidden from others

  Pouch                                      A dead player's bag on the ground

  Extract                                    Leaving through an exit with your bag. The only
                                             way to keep loot

  The Collector                              The unkillable creature that hunts the richest bag

  Storm                                      The shrinking safe zone

  Ephemeral Rollup (ER)                      MagicBlock's fast, short-lived runtime. Solana
                                             accounts are delegated to it for a raid

  Private Ephemeral Rollup (PER)             A rollup that runs inside secure hardware, so its
                                             data stays hidden

  VRF                                        Verifiable randomness: a random roll anyone can
                                             check afterwards

  Session key                                A temporary key that signs in-raid actions so the
                                             wallet doesn't pop up

  Free Play                                  Points-only mode. No real loot

Sources
       MagicBlock rollup quickstart (Rust, Anchor, TypeScript)
       MagicBlock tools: Session Keys, Unity SDK, SOAR
       Solana Unity SDK overview

Dead Drop: Product Requirements (PRD) v0.1

       Magic Router SDK
       MagicBlock Validator v1.0 and session fees
       Solana Unity SDK issues
       Google Play real-money policy
       Dead Drop whitepaper v0.1


```

## Diagram transcriptions

**Collector behaviour · 6 states** (PRD page 17):
Asleep (until 1:00) → Pick target (richest bag) → Hunt (4.5 m/s, paths) → Lock-on (within 8 m, 2 s) → Catch (target is out).
Hunt → Pick target again "every 3 s, or target extracts, dies or drops loot".
Lock-on → (flashbang) → Stunned (3 s, then immune) → resume Hunt.

**Raid lifecycle** (PRD page 12): Solana: Join + pay (USDC to escrow) → Lock + VRF (spawns, crates) → delegate raid accounts → MagicBlock rollups: Raid runs (inputs, ticks) → Extract (commit bag) → commit + undelegate → Solana: Settle (pay wallets). Bags and sealed calls run on the Private Rollup.
