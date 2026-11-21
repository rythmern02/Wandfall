# Dead Drop — Whitepaper v0.1

> Text extracted from the PDF export (Nov 21, 2026) with `pdftotext -layout`. Tables keep their column layout. The PDF is the original; diagrams are described in captions only.

```text

  ​Nov 21, 2026 · ​@Swarna Nagrani

TL;DR
Dead Drop is a battle royale where the loot is real. Up to 16 players drop into a small map
on their phones, crack open crates, fight over what's inside and try to get out alive. Get
out and the loot is in your wallet. Die and whoever got you takes your bag.

What makes it different:

      Nobody knows who's rich. What you carry is hidden from other players, so you can
      bluff, hide or play quiet.
      Except the Collector. An unkillable creature always hunts whoever carries the most.
      Being rich makes you strong, and it makes you hunted.
      The loot is real. Crates hold assets you actually own, like USDC, tokenized stocks and
      trading cards. You can hold them or sell them the second you extract.
      It all runs onchain, in real time. Every step, shot, crate roll and monster move runs on
      MagicBlock's rollups, so it's fast and anyone can check that it's fair.

Rounds take about 4 minutes and are built for a phone held in one hand. The whole pitch in
one line: a battle royale where the loot is real, nobody knows who's rich, except the
monster.

Why now
Web3 games failed because they were tokens wearing a game costume. A 2026 report
from Caladan found more than 90% of GameFi projects effectively dead, with funding to
studios down 93% by 2025. Players came for rewards and left when the rewards dried up.

We're flipping that. In Dead Drop the game comes first and the money is the loot. Nobody
gets paid just for logging in. You win real assets from other players by playing better than
them.

Two things only became possible recently:

   1. Real-time play onchain. MagicBlock's Ephemeral Rollups take over a few Solana
      accounts for a short session, run it fast and free, then hand the result back. Validator
      v1.0 shipped on 6 October 2026. A shooter that sends an action for every step was
      impossible on a normal chain. Now it isn't.

Dead Drop — Whitepaper v0.1

   2. Secrets onchain. Private Ephemeral Rollups keep data hidden inside secure hardware
      until the game says otherwise. That's what lets every player's bag stay secret while
      the game still knows who the richest player is.

We didn't invent the parts. MagicBlock's own idea list for its Entertainment Finance
hackathon includes an extraction dungeon, sealed vaults and scratch cards that pay out in
tokenized stock. Dead Drop puts the best of those into one game, with a battle royale on
top.

The game
A raid is a 4-minute round. You can leave richer or leave with nothing, and you choose
when to stop being greedy.

raid flow · one round, about 4 minutes

If you go down, you're not out of the action. You watch the rest of the raid, make calls and
queue for the next one.

A raid, second by second
   1. 0:00 Drop. 8 to 16 players spawn at the edges of a small map, with a pistol and an
      empty bag.
   2. 0:10 Crates. Crates are spread across the map. Opening one takes 2 seconds, and
      you're exposed while you do it.
   3. 0:45 First storm. The storm closes in every 45 seconds and pushes everyone toward
      the middle.
   4. 1:00 The hunt starts. The Collector wakes up and goes after whoever carries the
      most.

Dead Drop — Whitepaper v0.1

   5. 1:30 Exits open. Three extraction points open. Standing in one for 5 seconds gets you
      out.
   6. 4:00 End. Anyone still inside when the storm closes loses everything they carried.

Core mechanics
Every mechanic pushes the same decision: how much are you willing to carry, and for how
long?

Loot
Crates spawn across the map. When you open one, MagicBlock's VRF rolls what's inside
against a public odds table (see Economy). There are five tiers:

  Tier                   What's inside

  Common                 Small USDC amounts

  Uncommon               Larger USDC amounts

  Rare                   A slice of a tokenized stock

  Epic                   A full tokenized stock share or a graded trading
                         card

  Legendary              A big-ticket item, shown on the map once someone
                         opens it

Loot only counts once you extract. While you're inside, it's at risk.

Hidden bags
What you carry lives in a Private Ephemeral Rollup. Other players can't see it, and they
can't read it from the chain either. A player in an empty-looking corner could be holding
nothing or a Legendary. That creates bluffing: rich players act poor, poor players act rich
to scare others off.

The Collector
An unkillable creature that always hunts whoever carries the most value. It's the only
thing in the game that can see inside bags. It doesn't say what you have, but if it's coming
for you, everyone watching knows you're the richest player on the map.

You can't kill it, only slow it down:

      Stun it with a flashbang, found in some crates.

Dead Drop — Whitepaper v0.1

      Block it by closing a door behind you.
      Shake it off by dropping loot until someone else is richer.

The Collector is moved onchain by MagicBlock's automation plugin, so its path is public
and checkable. Nobody can claim it was rigged against them.

Combat
Combat is top-down twin-stick shooting, built for thumbs. There are three weapons
(pistol, shotgun, rifle), all found on the map and never bought. Down a player and their
whole bag drops for anyone to grab. Duos can revive a teammate within 10 seconds.

Zone
A storm closes in every 45 seconds, pushing everyone toward the middle and the fights.
The extraction points sit inside the storm's path, so leaving late is a gamble.

Extraction
Three exits open at 90 seconds. Extracting takes 5 seconds of standing still in the exit,
where you're exposed. Once you're out, the loot lands in your wallet, and you can hold it,
sell it or enter the next raid with it.

One rule that never bends
Nothing you can buy makes you stronger. Weapons, flashbangs and armour are found in
the raid. Money only buys looks, never power. That keeps the game fair, and it's the base
of our skill-game case (see Legal).

Modes
Free Play is how people find the game. Raids with real loot are the business. Everyone
starts in Free Play.

  Mode                        Players              Length    Loot

  Free Play                   4 to 16, bots fill   about 4   Points, skins and season rank. No cash
                              empty seats          min       value.

  Raid                        8 to 16 solo         about 4   Real assets, funded by entry fees
                                                   min

  Duos                        8 pairs              about 5   Real assets, split by the pair
                                                   min

Dead Drop — Whitepaper v0.1

  Mode                        Players     Length       Loot

  Night map                   8 to 12     about 5      Same as Raid, but dark, with a
                                          min          flashlight cone and a faster Collector

  Scheduled                   up to 16    about 4      Bigger sponsor-funded pools at fixed
  raids                                   min          times each evening

  Private lobby               2 to 16     host sets    Host-funded prizes, for streamers,
                                          it           communities and events

Why scheduled raids. A new game rarely has 16 people online at once. Fixed times bring
everyone together in one place, like HQ Trivia did, and make those raids worth streaming.

Bots are only in Free Play, and they're clearly marked. Raids never have bots, because a
bot in a paid raid would be the house playing against you for money.

The Night map is our nod to horror. It's the same game with less light, more sound and a
Collector that's harder to hear coming. The default map stays in daylight so the game
reads clearly in a muted clip.

Spectator calls
Anyone watching a raid can make sealed calls on how it ends, including players who just
died in it.

Examples of calls:

      Who extracts with the most?
      Does the player the Collector is chasing make it out?
      How many players extract at all?
      Does anyone open the Legendary crate?

Calls are sealed inside a Private Ephemeral Rollup until the raid ends, then everyone's calls
are revealed together. Nobody can copy the crowd or change their call at the last second.
Reading the hunt is the skill: a player the Collector is chasing is carrying the most, and
good watchers learn to spot it.

Calls use points, not money. They run on Intel, a points currency you earn by playing and
watching. You can't buy it or cash it out. Intel unlocks skins and puts you on the season
leaderboard. Betting real money on other people's matches counts as gambling almost
everywhere, so we keep it out of the game.

Calls are what let a streamer's audience play along without owning a phone wallet.

Dead Drop — Whitepaper v0.1

Technology
Dead Drop would break without MagicBlock. Take away any one piece and a core part of
the game stops working.

system architecture · clients, rollups, Solana

Players move and shoot on a fast rollup, bags and calls stay hidden on a private one, and
everything that matters settles on Solana.

  Piece                       Its job in Dead Drop               What breaks without it

  Ephemeral Rollup            Runs every step, shot, crate       A shooter can't pay a fee and
                              opening and extraction in real     wait for a block on every step
                              time, with no fee per action

  Private Ephemeral           Keeps bags and spectator calls     Without hidden bags there's no
  Rollup                      hidden, while the Collector can    bluffing, and everyone just
                              still check who's richest          chases the richest player

  VRF                         Rolls crate contents and spawn     Players would have to trust us
                              points, and anyone can check the   with the loot
                              roll afterwards

  Automation                  Moves the Collector and the        The monster would run on our
                              storm onchain on a fixed tick      server, and nobody could prove it
                                                                 was fair

Dead Drop — Whitepaper v0.1

  Piece                       Its job in Dead Drop            What breaks without it

  Solana mainnet              Holds entry fees and the loot   Nothing you win would really be
                              vault, and pays out when you    yours
                              extract

Rollup costs. MagicBlock's Validator v1.0 added a 0.003 SOL session fee. We pay it once
per raid, split across the lobby, and actions inside the raid cost players nothing.

Client. Unity, one codebase for Android, iOS and WebGL. 2D top-down, so it runs on
budget phones. The phone predicts movement locally and the rollup has the final say, so
the game feels instant and still can't be cheated.

Wallets. On Seeker we use Mobile Wallet Adapter and Seed Vault. Everyone else gets an
embedded wallet behind an email login, so trying Free Play takes no setup.

Economy
The house never bets against players. Entry fees buy the loot first, and only then does
VRF hide it in crates. We know exactly what's in a raid before anyone drops in.

planned split · one $5 raid of 16 players, typed in chat

For each raid we buy the loot pool up front (USDC, stock slices, cards) to match the entry
fees. VRF then shuffles that exact pool into the crates. Nothing is created out of thin air,
and we can never owe more than we hold.

Dead Drop — Whitepaper v0.1

planned crate table · design targets, typed in chat

What each tier holds is printed in the app before you join. Over a season the payouts
match the table, and anyone can check every roll onchain.

  Revenue stream              How it works                            Where

  Raid fee                    10% of entry fees, taken at the start   Seeker and web, allowed
                                                                      regions only

  Season Pass                 $4.99 per 8-week season, cosmetic       Everywhere
                              rewards only

  Skins                       Characters, weapon skins, extraction    Everywhere
                              effects, bag designs

  Sponsored                   Brands and protocols fund a headline    Everywhere
  Legendaries                 item in scheduled raids

  Private lobbies             Streamers, colleges and communities     Everywhere
                              host their own raids

  Events                      Sponsors pay for live raids at events   Event cities

No token at launch. A token turns players into farmers and turns the team's attention to
the token price. Dead Drop's money is the loot. If a token ever comes, it'll be paid for out of
raid fees and will never affect who extracts.

Dead Drop — Whitepaper v0.1

Market and competition
Nobody has built a real-time extraction royale where the loot is real assets. The pieces
exist in separate products, and none of them combines all three: a shooter, real stakes,
and hidden information.

  Product                       What it does well              What it's missing

  Free Fire                     Huge mobile battle royale      Nothing you win is yours
                                audience

  FTW by Jungle                 A real-stakes mobile shooter   No extraction, no hidden
                                on Solana, with 3-minute 10-   loot, no monster
                                player Showdowns

  Slimecoin by Supersize        Real-time onchain play on      A casual eat-to-grow game,
                                MagicBlock, coins you can      with nothing hidden
                                cash out anytime

  Packs on Jupiter and Magic    Real cards and collectibles    You open them alone.
  Eden (Collector Crypt,        inside packs                   There's no game.
  Phygitals)

  Extraction shooters on PC     Proven tension: carry loot,    Loot has no real-world value,
  and console                   risk it, get out               and they aren't on phones

Where players come from: Solana's phone, Seeker. Over 10,000 Seeker users sign onchain
transactions every day, and Saga and Seeker together have shipped over 200,000 units.
Solana Mobile's dApp Store has also started featuring onchain games in its own spotlight
row.

Where the loot comes from: tokenized stocks already trade on Solana. In one live
campaign, five AI agents traded tokenized stocks onchain with real money. We don't
create any assets ourselves. We buy existing ones for the loot pool.

The honest risk is that a funded studio copies the idea. Our answer is to ship first on
Seeker, keep MagicBlock close, and run live raids at Web3Spell Labs events, which have
drawn 1,500+ attendees across 75+ events.

Go to market
We grow the crowd one full lobby at a time, starting with people who already carry a
Solana phone.

   1. Hackathon demo. We launch at MagicBlock's Solana Blitz with a playable raid, then
      apply to MagicBlock Forge, its program for teams shipping on its mainnet.

Dead Drop — Whitepaper v0.1

   2. Seeker first. We launch on the Solana dApp Store with a Seeker quest: extract 3 times
      and get a launch skin. Seeker owners get a badge on their bag.
   3. Scheduled raids. Two raids a night at fixed times, each with a sponsor-funded
      Legendary crate. Every raid is streamed.
   4. Streamers. We give private lobbies to 30 crypto and mobile-gaming streamers. Chat
      makes calls on stream, and Collector chases make the clips.
   5. Live events. Web3Spell Labs runs Dead Drop raids on a big screen at its community
      events and at side events around major conferences. Sponsors fund the Legendary
      crates.
   6. Clips as marketing. Every extraction with an Epic or better, and every Collector kill,
      creates a share card with the replay link built in.

Targets for the first 90 days after the Seeker launch: 10,000 installs, 1,500 daily players,
40% of new players back on day 7, and every scheduled raid full. These are goals, not
forecasts. We'll publish the real numbers either way.

Roadmap
Fun first, money last. Free Play launches on Seeker on 15 March 2027. Real loot only arrives
after the legal opinion, and stocks come last.

plan dates · typed in chat · Nov 2026 to Jul 2027

What each step has to prove before the next one starts:

      Blitz build (Nov 2026): one map, up to 8 players, crates, the Collector and extraction,
      all on MagicBlock. This proves the core raid is fun and runs onchain.

Dead Drop — Whitepaper v0.1

      Event playtests (Dec 2026 to Jan 2027): raids on a big screen at Web3Spell Labs
      events, on devnet. This proves strangers understand the game without a tutorial.
      Seeker beta (Feb to Mar 2027): 200 testers. This proves players come back for more
      raids without being paid to.
      Seeker launch (15 Mar 2027): Free Play, Duos, the Night map, season 1. This proves we
      can fill scheduled raids.
      USDC loot (from 1 May 2027): paid raids in cleared US states, with USDC-only loot.
      This proves the business works.
      Stores (from 1 Jun 2027): Free Play on Google Play and the App Store.
      Stock loot (from 1 Jul 2027, if cleared): tokenized stocks and cards in crates, region
      by region.

If a step doesn't prove what it should, we fix the game before moving on.

Legal, safety and fair play
The hackathon build runs on devnet with test assets only. Real-loot raids launch only
where counsel signs off, and only for verified adults. This section is our plan, not legal
advice.

Where real-loot raids can run:

  Region                      Free   Raids with real loot              Why
                              Play

  United States               Yes    Only in states that allow skill   Skill contests are decided state
                                     tournaments                       by state. Skillz, for example, runs
                                                                       cash contests in 45 states.

  Singapore                   Yes    No                                All gambling is illegal unless
                                                                       licensed, even when run from
                                                                       outside the country

  India                       Yes    No                                The 2025 law bans all online
                                                                       money games

  Everywhere                  Yes    Off until counsel clears that     Default is off
  else                               country

The hard question: stocks as loot. Putting tokenized stocks in crates raises two
questions, about securities and about gambling. Not every tokenized stock can be offered
to every player. Each region gets its own loot table, with only assets that are legal there,

Dead Drop — Whitepaper v0.1

falling back to USDC. We'll get a written legal opinion before any stock goes into a real
crate.

Why we think Dead Drop is a game of skill:

      What you win depends on aim, movement, positioning, when you extract and how you
      handle the Collector, not on a single roll.
      Crate contents are random, but who gets out with them is decided by play.
      Nothing you can buy gives you power.
      Entry fees and the loot pool are fixed and shown before you join.

We'll test this with real match data (do the same players keep extracting with more?) and
publish the results before real-loot raids open.

App stores. Google Play doesn't allow games where you pay for a chance at prizes of real
value unless they're licensed. Our Play Store and App Store builds are Free Play only. Real-
loot raids run on the Solana dApp Store and the web.

Keeping players safe:

      Real-loot raids need an 18+ ID check and location checks, with one account per
      person.
      Players can set daily spend limits, take breaks and self-exclude with one tap.
      The Night map has a content warning and is opt-in.
      Anti-cheat starts from the rollup: every move is checked onchain, so a modified app
      can't teleport, see through walls or change loot.

Risks and open questions
The biggest risk is the feel. If shooting on a phone feels slow or mushy, nothing else
matters.

  Risk                          What would show it              What we do

  Combat feels laggy            Players say the shots don't     Predict movement on the
                                land, or input delay over 100   device, keep maps small, tune
                                ms                              with MagicBlock's team

  Not enough players at         Raids waiting more than 90      Scheduled raids, smaller
  once                          seconds                         lobbies, bots in Free Play only

  The Collector feels unfair    Rich players quit instead of    Tune its speed, add more doors
                                running                         and flashbangs, show a warning
                                                                before it locks on

Dead Drop — Whitepaper v0.1

  Risk                           What would show it              What we do

  Stocks can't be used as        Counsel says no in a region     Use a USDC-only loot table
  loot somewhere                                                 there

  Raids feel like luck           Top players don't stay on top   Fewer crates, more map
                                 from week to week               control, rarer flashbangs

  A funded studio copies         A polished clone on Seeker      Ship first, own the events and
  us                                                             streamers, ship every week

Open questions:

      8, 12 or 16 players: which lobby size feels best on a phone?
      Should the Collector lock on at a fixed bag value, or always chase the richest player?
      Which tokenized stocks and card vaults can we source for each region?
      Is a 10% house fee right, or does a lower fee fill raids faster?

Sources
      Solana Blitz v10, MagicBlock (Luma)
      MagicBlock Validator v1.0 (Solana Compass)
      Slimecoin launch (MagicBlock newsletter)
      Caladan web3 gaming report (CoinDesk)
      Seeker daily users (SolanaFloor)
      Solana dApp Store passes 1,561 apps (Solana Compass)
      Agents of Wall Street, tokenized stocks on Solana (LI.FI)
      Opening packs on Jupiter
      FTW by Jungle (Bankless)
      Free Fire India relaunch (TechCrunch)
      Google Play real-money policy
      Singapore MSF on illegal gambling
      India online gaming rules (PIB)
      US skill gaming by state
      MagicBlock's Entertainment Finance idea thread on X (extraction dungeon, storage
      wars, stock scratchers), shared by the author as screenshots


```
