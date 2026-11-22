// Free Play devnet keeper for two Unity clients. Both players connect their own funded devnet wallet.
import { DeadDrop, loadKeypair, Mode, RaidState } from "../sdk";

async function main() {
  const dd = new DeadDrop(loadKeypair());
  const { id, raid } = await dd.createRaid({ mode: Mode.FreePlay, maxPlayers: 2 });
  dd.log(`Free Play raid #${id}: select PLAY FREE RAID on both Unity clients.`);
  await dd.waitFor(
    () => dd.fetchRaid(raid, false),
    (state: any) => state != null && (state.state !== RaidState.Lobby || state.playerCount === 2),
    "two Unity players",
    300_000,
    1000,
  );
  const lobby = await dd.fetchRaid(raid, false);
  if (lobby?.state !== RaidState.Lobby || lobby.playerCount !== 2)
    throw new Error(`Raid #${id} is no longer an open lobby.`);

  const owners = await dd.lockToLive(raid);
  dd.log(`Raid #${id} live on the Private ER.`);
  await dd.waitFor(
    () => dd.fetchRaid(raid),
    (state: any) => state?.state === RaidState.Ended,
    "raid end",
    330_000,
    2000,
  );
  await dd.end(raid);
  await dd.settle(raid, owners);
  dd.log(`Raid #${id} settled.`);
}

main().catch(error => {
  console.error(error instanceof Error ? error.message : String(error));
  process.exitCode = 1;
});
