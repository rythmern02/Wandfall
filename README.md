<p align="center">
  <img src="docs/img/wandfall-logo.png" alt="WandFall" width="680">
</p>

<h1 align="center">WandFall</h1>

<p align="center"><strong>A wizard extraction game on Solana devnet.</strong></p>

Enter Moonroot Grove, duel rival Wardens, and get out with the relics you claim. The more valuable your bag becomes, the more likely the Collector is to hunt you. Other Wardens can see that you carry something. The Collector can sense what it is worth.

| | |
| --- | --- |
| **Play on the web** | [wandfall-sol.vercel.app](https://wandfall-sol.vercel.app/) is the intended WebGL URL. The Vercel deployment is pending. |
| **Download** | [Android APK](https://github.com/rythmern02/Wandfall/releases/download/v0.1.0/WandFall.apk) · [WebGL ZIP](https://github.com/rythmern02/Wandfall/releases/download/v0.1.0/WandFall-WebGL.zip) |
| **Watch** | [2-minute gameplay demo](https://github.com/rythmern02/Wandfall/releases/download/v0.1.1/WandFall-Demo.mp4) · [Captions](https://github.com/rythmern02/Wandfall/releases/download/v0.1.1/WandFall-Demo.srt) |
| **Platforms** | Unity 6.3, WebGL and Android |
| **Hackathon** | MagicBlock Solana Blitz · Entertainment Finance |
| **Network** | Solana devnet and MagicBlock Private Ephemeral Rollup |

## Inside Moonroot Grove

| Enter the grove | Cast under pressure |
| --- | --- |
| ![WandFall lobby in Moonroot Grove](docs/img/wandfall-lobby.webp) | ![Spell practice in Moonroot Grove](docs/img/wandfall-practice.webp) |

- **Fight.** Start with Torpora. Find Mortis Verbum in a chest for close-range fights. Each incantation has a distinct voice and cast effect.
- **Loot.** Opening a chest takes time. Carry relics, armour, healing, and Flash pickups in a six-slot private bag.
- **Break away.** Flash stuns the nearby Collector long enough to escape. Follow the storm and pick an exit before the route closes.
- **Extract.** Hold the extraction point to carry your relic value out. Free Play uses devnet test tokens.
- **Host or watch.** The keeper fills empty Free Play seats with bots. Private lobby codes and a public watcher view let groups run their own raids.

## Why the raid uses MagicBlock

| Requirement | Implementation |
| --- | --- |
| Responsive duels | The Private Ephemeral Rollup runs movement, casts, doors, and extraction. A session key signs actions during the raid after wallet approval. |
| Private loot with an informed enemy | Other Wardens and spectators see public positions and health. The rollup enforces private bags and lets the Collector select the richest target. |
| Verifiable randomness | One VRF draw chooses public spawns and the loot pool. A second draw privately shuffles crate contents, with verification available after the raid. |
| A moving world | A scheduled crank advances the storm and the Collector. The Solana vault handles escrow, payout, and rollover. |

[Architecture and account visibility](docs/architecture.md) · [Playtest evidence and current gaps](docs/STATUS.md)

## Run the demo locally

The [v0.1.0 release](https://github.com/rythmern02/Wandfall/releases/tag/v0.1.0) includes the Unity WebGL export. Unzip it, serve the folder containing `index.html` over HTTP, and choose **Practice Spells**. **Play Free Raid** uses a devnet wallet and a running keeper.

1. Open `client/` in **Unity 6000.3.29f1** and load `Assets/DeadDrop/Data/Warehouse.unity`. Press Play, then choose **Practice Spells**. On desktop, use **WASD**, **Shift**, **mouse**, **1/2** to choose a spell, and **Q** for the practice guardian.
2. For a browser build, install the Unity WebGL module, switch to WebGL, and run the existing `DeadDrop.EditorTools.DeadDropBuild.BuildWebGLCli` build method. Serve the output over HTTP. The build from this session is in `client/Builds/WandFallWebGL/`.

   ```sh
   python3 -m http.server 8789 --bind 127.0.0.1 --directory client/Builds
   ```

   Open [the local WandFall build](http://127.0.0.1:8789/WandFallWebGL/).

3. To run Free Play, install the keeper dependencies and use a configured project host key on **devnet**. The keeper resumes its lobby or opens a new one.

   ```sh
   cd tools
   yarn install --frozen-lockfile
   yarn tsx keeper/host.ts --web http://127.0.0.1:8789/WandFallWebGL
   ```

   Use a devnet-funded test wallet to join. Add `--private` for a lobby code and spectator link. See the [handoff](docs/HANDOFF_PROMPT.md) for environment details.

In a live raid, use **E** to interact with a chest, door, or extraction point, **B** to access the bag, and **R** to recharge spell charges.

## What has been verified

- Two Unity clients traded hits in devnet raid #14. The surviving Warden extracted a relic and received the recorded test-token payout.
- In devnet raid #21, a Unity player joined through Free Play, bots filled the lobby, and a separate watcher received public state without bag access. Unity showed results after settlement.
- The current WebGL build spectated scripted devnet raid #24 live and displayed its results. The raid recorded four opened crates, one elimination, and private bag isolation. [Raid record](docs/raids/raid-24.json)
- The revised demo records the player view during actual devnet playtests. It shows the bag gaining relics and Heal, a Torpora duel, a Collector lunge and catch, and a timed extraction with a relic still in the bag. The test participants were scripted.
- The WandFall APK passed an emulator check for the lobby, touch entry, and the practice guardian. Physical-device checks, a fresh browser-wallet playtest, and a public demo URL are pending.
- Custos Lucis is practice-only in this release. Lux Hasta has a defined cast and voice asset and is disabled in the active loot table.

## Repository

| Directory | Role |
| --- | --- |
| [client](client) | Unity client, wizard model, forest, spell audio and effects |
| [programs](programs) | Anchor game and settlement vault programs |
| [tools/keeper](tools/keeper) | Lobby hosting, bots, devnet tools |
| [docs](docs) | Architecture, playtest evidence and decisions |
| [tools/demo](tools/demo) | Reproducible demo script and edit tools |

`cargo test --release -p dead_drop_game` runs the game rule suite, including the loot conservation check.

Built by **Web3Spell Labs**. [Art and audio credits](client/ASSET_LICENSES.md).
