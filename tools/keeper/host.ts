// Phase 4 host / matchmaker (devnet only). Two modes:
//
//   Free Play (default): keeps one Free Play lobby open at a time. When the first player joins, it waits
//   `rules.botFillS` seconds (15 s, PRD F3) or until the lobby is full, fills the empty seats with marked
//   bots (rookie / regular / veteran, PRD F17), runs the raid, settles it, and opens the next lobby.
//     npx tsx keeper/host.ts [--seats 4] [--once]
//
//   Private lobby (PRD F18): the host picks the rules, gets a join code, link and QR, then starts the
//   raid when everyone is in (Enter) or when the lobby is full. No bots in private lobbies (program rule).
//     npx tsx keeper/host.ts --private [--seats 6] [--collector off] [--storm 150] [--web http://127.0.0.1:8789/WebGL]
//
// Players join from the app with PLAY FREE RAID or JOIN CODE; anyone can watch with WATCH RAID.
import { Connection, Keypair, LAMPORTS_PER_SOL, PublicKey, SystemProgram } from "@solana/web3.js";
import readline from "readline";
import { DeadDrop, loadKeypair, Mode, pdas, RaidState, sleep, testKey } from "../sdk";
import { Agent, SKILLS, step } from "../bots/brain";
// eslint-disable-next-line @typescript-eslint/no-var-requires
const qrcode = require("qrcode-terminal");

const argv = process.argv;
const has = (k: string) => argv.includes(k);
const arg = (k: string, d: string) => { const i = argv.indexOf(k); return i > 0 && argv[i + 1] ? argv[i + 1] : d; };
const PRIVATE = has("--private");
const SEATS = Math.max(2, Math.min(8, +arg("--seats", PRIVATE ? "6" : "4")));
const COLLECTOR = arg("--collector", "on") !== "off";
const STORM = Math.max(25, Math.min(400, +arg("--storm", "100")));
const WEB = arg("--web", "http://127.0.0.1:8789/WebGL").replace(/\/$/, "");
const STEP_MS = 100;
const RETRY_MS = 3_000;
const LOBBIES_TO_SCAN = 8n; // Same window as the Unity Free Play join flow.

class RaidNeedsRecovery extends Error {}

async function main() {
  const dd = new DeadDrop(loadKeypair());
  if (PRIVATE) return hostPrivate(dd);
  for (;;) {
    try {
      await freePlay(dd);
    } catch (error) {
      if (has("--once") || error instanceof RaidNeedsRecovery) throw error;
      dd.log("could not run Free Play:", error instanceof Error ? error.message : String(error));
      await sleep(RETRY_MS);
    }
    if (has("--once")) return;
  }
}

// ------------------------------------------------------------------ Free Play

async function openOrResumeLobby(dd: DeadDrop) {
  const account = await dd.base.getAccountInfo(pdas.config());
  if (!account) throw new Error("Devnet game config is unavailable.");
  const config = dd.decode("config", account.data);
  const created = BigInt(config.raidsCreated.toString());
  const recent = [];
  for (let offset = 1n; offset <= created && offset <= LOBBIES_TO_SCAN; offset++) {
    const id = created - offset;
    recent.push({ id, raid: pdas.raid(id) });
  }
  const accounts = recent.length ? await dd.base.getMultipleAccountsInfo(recent.map(({ raid }) => raid)) : [];
  for (const [index, info] of accounts.entries()) {
    if (!info?.owner.equals(dd.game.programId)) continue;
    const lobby = dd.decode("raid", info.data);
    if (lobby?.state === RaidState.Lobby && lobby.mode === Mode.FreePlay && lobby.host.equals(dd.payer.publicKey)) {
      dd.log(`Resuming Free Play raid #${recent[index].id}.`);
      return recent[index];
    }
  }
  return dd.createRaid({ mode: Mode.FreePlay, maxPlayers: SEATS });
}

function humanCount(lobby: any) {
  let count = 0;
  for (let seat = 0; seat < lobby.playerCount; seat++) {
    if (!(lobby.botMask & (1 << seat))) count++;
  }
  return count;
}

async function freePlay(dd: DeadDrop) {
  const { id, raid } = await openOrResumeLobby(dd);
  let lobby = await dd.fetchRaid(raid, false);
  if (lobby?.state !== RaidState.Lobby) return;
  const capacity = lobby.rules.maxPlayers;
  const fillMs = (lobby.rules.botFillS ?? 15) * 1000;
  let firstJoin = 0;
  dd.log(`Free Play raid #${id} open (${capacity} seats). Tap PLAY FREE RAID in the app.`);
  while (lobby?.state === RaidState.Lobby) {
    if (humanCount(lobby) === 0) firstJoin = 0;
    else {
      if (!firstJoin) {
        firstJoin = Date.now();
        dd.log(`First Warden in. Bots fill empty seats in ${fillMs / 1000} s.`);
      }
      if (lobby.playerCount >= capacity || Date.now() - firstJoin >= fillMs) break;
    }
    await sleep(1000);
    lobby = await dd.fetchRaid(raid, false);
  }
  if (lobby?.state !== RaidState.Lobby) return;

  // Fill the empty seats with bots. A human can still take a seat in the race; then the bot join fails.
  const botKeys = Array.from({ length: humanCount(lobby) < capacity ? capacity - 1 : 0 }, (_, k) => ({
    key: testKey(`bot-${k}`),
    skill: k % SKILLS.length,
  }));
  const seated = (state: any, key: PublicKey) =>
    state.players.slice(0, state.playerCount).some((owner: PublicKey) => owner.equals(key));
  const waiting = botKeys.filter(({ key }) => !seated(lobby, key.publicKey))
    .slice(0, capacity - lobby.playerCount);
  await Promise.all(waiting.map(async ({ key }) => {
    try {
      await fund(dd, key.publicKey);
      await dd.join(raid, key, { bot: true, session: false });
    } catch (error) {
      dd.log("bot could not join:", error instanceof Error ? error.message.split("\n")[0] : String(error));
    }
  }));
  lobby = await dd.fetchRaid(raid, false);
  if (lobby?.state !== RaidState.Lobby) return;
  const humans = humanCount(lobby);
  const minReachedMs = Number(lobby.minReachedTs) * 1000;
  const canLock = lobby.playerCount >= capacity || (lobby.playerCount >= lobby.rules.minPlayers &&
    minReachedMs > 0 && Date.now() >= minReachedMs + lobby.rules.lobbyWaitS * 1000);
  if (!humans || !canLock) {
    throw new Error(`Raid #${id} is waiting for players or bots (${lobby.playerCount}/${capacity} seats).`);
  }
  const bots = botKeys.filter(({ key }) =>
    lobby.players.slice(0, lobby.playerCount).some((owner: PublicKey, seat: number) =>
      !!(lobby.botMask & (1 << seat)) && owner.equals(key.publicKey)));
  dd.log(`Starting raid #${id}: ${humans} Warden(s) + ${bots.length} bot(s) (${bots.map((b) => SKILLS[b.skill].name).join(", ") || "none"}). Lobby wait ${((Date.now() - firstJoin) / 1000).toFixed(1)} s.`);

  try {
    const owners = await dd.lockToLive(raid);
    dd.log(`Raid #${id} live on the Private ER (${((Date.now() - firstJoin) / 1000).toFixed(1)} s after the first join).`);
    await playBots(dd, raid, owners, bots);
    await dd.end(raid);
    await dd.settle(raid, owners);
  } catch (error) {
    const state = await dd.fetchRaid(raid, false).catch(() => null);
    if (state?.state === RaidState.Lobby) throw error; // Retry the same lobby if the lock never landed.
    if (state?.state === RaidState.Settled) {
      dd.log(`Raid #${id} settled.`);
      return;
    }
    throw new RaidNeedsRecovery(`Raid #${id} needs recovery before opening another lobby: ${error instanceof Error ? error.message : String(error)}`);
  }
  dd.log(`Raid #${id} settled.`);
}

/** Devnet SOL for a bot's rent (PlayerState, bag, pouches). */
async function fund(dd: DeadDrop, key: PublicKey) {
  if ((await dd.base.getBalance(key)) >= 0.03 * LAMPORTS_PER_SOL) return;
  await dd.sendBase([SystemProgram.transfer({ fromPubkey: dd.payer.publicKey, toPubkey: key, lamports: 0.05 * LAMPORTS_PER_SOL })], [dd.payer], "fund bot");
}

/** Run the bots' brains against live rollup state until the raid ends. */
async function playBots(dd: DeadDrop, raid: PublicKey, owners: PublicKey[], bots: { key: Keypair; skill: number }[]) {
  const watch = await dd.tee();
  let raidState: any = dd.decode("raid", (await watch.getAccountInfo(raid))!.data);
  const players: any[] = await Promise.all(owners.map((o) => dd.fetchPlayer(raid, o)));
  const subs = [watch.onAccountChange(raid, (ai) => { if (ai.owner.equals(dd.game.programId)) raidState = dd.decode("raid", ai.data); }, { commitment: "processed" })];
  owners.forEach((o, i) => subs.push(watch.onAccountChange(pdas.player(raid, o), (ai) => { if (ai.owner.equals(dd.game.programId)) players[i] = dd.decode("playerState", ai.data); }, { commitment: "processed" })));
  const agents: { agent: Agent; index: number; skill: number }[] = [];
  for (const b of bots) {
    const index = owners.findIndex((o) => o.equals(b.key.publicKey));
    if (index < 0) continue;
    const conn: Connection = await dd.tee(b.key);
    agents.push({ index, skill: b.skill, agent: { owner: b.key.publicKey, signer: b.key, conn, counter: 0, lastFire: 0, lastFinish: 0, stats: { sent: 0, failed: 0, actions: {} } } });
  }
  let blockhash = (await watch.getLatestBlockhash()).blockhash;
  const bhTimer = setInterval(() => watch.getLatestBlockhash().then((b) => (blockhash = b.blockhash)).catch(() => {}), 5000);
  const busy = agents.map(() => false);
  const loops = agents.map((a, i) => setInterval(() => {
    if (busy[i] || raidState.state !== RaidState.Live) return;
    busy[i] = true;
    const me = players[a.index];
    step(dd, raid, raidState, players, me, a.agent, blockhash, { shoot: true, bagNonEmpty: !!me?.bagNonempty, skill: a.skill })
      .catch(() => {}).finally(() => (busy[i] = false));
  }, STEP_MS));
  let lastLog = 0;
  let lastTick = raidState.tick;
  let lastProgress = Date.now();
  let lastCheck = lastProgress;
  try {
    while (raidState.state === RaidState.Live) {
      const now = Date.now();
      if (raidState.tick > lastTick) {
        lastTick = raidState.tick;
        lastProgress = now;
      } else if (now - lastProgress >= 5_000 && now - lastCheck >= RETRY_MS) {
        lastCheck = now;
        const snapshot = await dd.fetchRaid(raid).catch(() => null);
        if (snapshot && !snapshot.delegated && snapshot.tick >= raidState.tick) raidState = snapshot;
        if (raidState.state === RaidState.Live && raidState.tick <= lastTick && now - lastProgress >= 60_000) {
          throw new Error(`No rollup tick progress since tick ${lastTick}.`);
        }
      }
      if (now - lastLog > 30_000) {
        lastLog = now;
        const alive = players.filter((p) => p?.status === 0).length;
        dd.log(`tick ${raidState.tick}  alive ${alive}/${owners.length}  extracted ${players.filter((p) => p?.status === 2).length}`);
      }
      await sleep(100);
    }
  } finally {
    loops.forEach(clearInterval);
    clearInterval(bhTimer);
    await Promise.all(subs.map((s) => watch.removeAccountChangeListener(s).catch(() => {})));
  }
}

// ------------------------------------------------------------------ Private lobby

async function hostPrivate(dd: DeadDrop) {
  const { id, raid } = await dd.createRaid({ mode: Mode.Private, maxPlayers: SEATS, collector: COLLECTOR, stormPct: STORM });
  const join = `${WEB}/?raid=${id}`;
  const watch = `${WEB}/?watch=${id}`;
  console.log(`\n  PRIVATE LOBBY  #${id}\n  Seats ${SEATS}  ·  Collector ${COLLECTOR ? "on" : "off"}  ·  Storm ${STORM}%\n`);
  console.log(`  Join code:   ${id}     (in the app: JOIN CODE)`);
  console.log(`  Join link:   ${join}`);
  console.log(`  Big screen:  ${watch}     (spectator view, bags stay hidden)\n`);
  qrcode.generate(join, { small: true });
  console.log("\n  Press Enter to start once at least 2 Wardens are in. The raid starts by itself when full.\n");

  let startRequested = false;
  const rl = readline.createInterface({ input: process.stdin });
  rl.on("line", () => (startRequested = true));
  let lastCount = -1;
  for (;;) {
    const lobby: any = await dd.fetchRaid(raid, false);
    if (lobby.playerCount !== lastCount) {
      lastCount = lobby.playerCount;
      dd.log(`${lobby.playerCount}/${SEATS} Wardens in the lobby.`);
    }
    if (lobby.playerCount >= SEATS || (startRequested && lobby.playerCount >= 2)) break;
    if (startRequested) { dd.log("Need at least 2 Wardens to start."); startRequested = false; }
    await sleep(1000);
  }
  rl.close();
  const owners = await dd.lockToLive(raid);
  dd.log(`Private raid #${id} live.`);
  await dd.waitFor(() => dd.fetchRaid(raid), (s: any) => s?.state === RaidState.Ended, "raid end", 30 * 60_000, 2000);
  await dd.end(raid);
  await dd.settle(raid, owners);
  dd.log(`Private raid #${id} settled.`);
  process.exit(0);
}

main().catch((error) => {
  console.error(error instanceof Error ? error.message : String(error));
  process.exitCode = 1;
});
