// Full raid on devnet, end to end: lobby -> lock (VRF) -> delegate to the Private ER -> private bags +
// private crate VRF -> 20 Hz crank -> players + bots play via the rollup -> end -> settle on Solana.
// Usage: npx tsx keeper/raid.ts [--players 2] [--bots 2]
import { Keypair, LAMPORTS_PER_SOL, PublicKey, SystemProgram } from "@solana/web3.js";
import { getAssociatedTokenAddressSync } from "@solana/spl-token";
import fs from "fs";
import path from "path";
import { DeadDrop, loadKeypair, pdas, testKey, sleep, RaidState, Mode, TEE_RPC } from "../sdk";
import { Agent, step } from "../bots/brain";

const arg = (k: string, d: number) => { const i = process.argv.indexOf(k); return i > 0 ? +process.argv[i + 1] : d; };
const HUMANS = arg("--players", 2);
const BOTS = arg("--bots", 2);
const STEP_MS = arg("--step-ms", 100);
const PEACEFUL = process.argv.includes("--peaceful");
const PRIVATE_NO_COLLECTOR = process.argv.includes("--private-no-collector"); // private lobby, host turned the Collector off
const FEE = BigInt(arg("--fee", 0)) * 1_000_000n; // humans don't shoot; good for showing extraction + payouts

async function main() {
  const dd = new DeadDrop(loadKeypair());
  const t0 = Date.now();
  const timings: Record<string, number> = {};
  const mark = (k: string) => { timings[k] = Math.round((Date.now() - t0) / 100) / 10; dd.log(`${k} @ ${timings[k]}s`); };
  const humans = Array.from({ length: HUMANS }, (_, i) => testKey(`player-${i}`));
  const bots = Array.from({ length: BOTS }, (_, i) => testKey(`bot-${i}`));
  // Devnet test SOL for rent (PlayerState, Bag, 2 Pouches, permission prefunds, session top-up).
  const need = [...humans, ...bots];
  for (const k of need) {
    if ((await dd.base.getBalance(k.publicKey)) < 0.03 * LAMPORTS_PER_SOL)
      await dd.sendBase([SystemProgram.transfer({ fromPubkey: dd.payer.publicKey, toPubkey: k.publicKey, lamports: 0.05 * LAMPORTS_PER_SOL })], [dd.payer], "fund test key");
  }
  const { id, raid } = await dd.createRaid(PRIVATE_NO_COLLECTOR ? { mode: Mode.Private, maxPlayers: HUMANS + BOTS, collector: false, fee: FEE } : { mode: Mode.FreePlay, maxPlayers: HUMANS + BOTS });
  mark("created");
  const sessions: (Keypair | null)[] = [];
  let approvals = 0;
  for (const h of humans) { sessions.push(await dd.join(raid, h, { session: true, fee: FEE })); approvals++; }
  for (const b of bots) { await dd.join(raid, b, { bot: true, session: false }); }
  mark("joined");
  const owners = await dd.lockToLive(raid, FEE > 0n ? 1 : 0);
  mark("live");

  // Agents: humans sign with their session key (no wallet), bots sign with their own key.
  const keyOf = new Map<string, Keypair>();
  humans.forEach((h, i) => keyOf.set(h.publicKey.toBase58(), sessions[i]!));
  bots.forEach((b) => keyOf.set(b.publicKey.toBase58(), b));
  const agents: Agent[] = [];
  for (const o of owners) {
    const signer = keyOf.get(o.toBase58())!;
    agents.push({ owner: o, signer, conn: await dd.tee(signer), counter: 0, lastFire: 0, lastFinish: 0, stats: { sent: 0, failed: 0, actions: {} } });
  }
  const watch = await dd.tee();
  // Live state via account subscriptions (pushed by the rollup), like the game client does.
  let raidState: any = dd.decode("raid", (await watch.getAccountInfo(raid))!.data);
  const players: any[] = await Promise.all(owners.map((o) => dd.fetchPlayer(raid, o)));
  watch.onAccountChange(raid, (ai) => { if (ai.owner.equals(dd.game.programId)) raidState = dd.decode("raid", ai.data); }, { commitment: "processed" });
  owners.forEach((o, i) => watch.onAccountChange(pdas.player(raid, o), (ai) => { if (ai.owner.equals(dd.game.programId)) players[i] = dd.decode("playerState", ai.data); }, { commitment: "processed" }));
  let blockhash = (await watch.getLatestBlockhash()).blockhash;
  const bhTimer = setInterval(() => watch.getLatestBlockhash().then((b) => (blockhash = b.blockhash)).catch(() => {}), 5000);
  let lastTick = -1;
  const ticksSeen: { t: number; ms: number }[] = [];
  const busy = agents.map(() => false);
  const loops = agents.map((a, i) => setInterval(() => {
    if (busy[i] || raidState.state !== RaidState.Live) return;
    busy[i] = true;
    step(dd, raid, raidState, players, players[i], a, blockhash, { shoot: !(PEACEFUL && i < HUMANS), bagNonEmpty: !!players[i]?.bagNonempty, extractEarly: PEACEFUL && i < HUMANS }).catch(() => {}).finally(() => (busy[i] = false));
  }, STEP_MS));
  while (raidState.state === RaidState.Live) {
    if (raidState.tick !== lastTick) { lastTick = raidState.tick; ticksSeen.push({ t: lastTick, ms: Date.now() }); }
    if (raidState.tick % 200 < 5 && Date.now() % 1000 < 60) dd.log(`tick ${raidState.tick} alive=${raidState.aliveMask.toString(2)} extracted=${raidState.extractedMask.toString(2)} collector=${raidState.collector.state}/${raidState.collector.target} crates=${raidState.crates.slice(0, raidState.crateCount).filter((c: any) => c.opened).length}/${raidState.crateCount}`);
    await sleep(50);
  }
  loops.forEach(clearInterval);
  clearInterval(bhTimer);
  mark("ended");
  // Privacy check: each human reads their own bag with the session key (no wallet prompt); an outsider can't.
  const outsider = Keypair.generate();
  const bagReads = await Promise.all(owners.slice(0, HUMANS).map(async (o, i) => ({
    ownSessionKey: await dd.fetchOwnBag(raid, o, sessions[i]!).then((b: any) => (b ? "readable" : "hidden")).catch((e) => "err " + e.message),
    outsider: await dd.fetchOwnBag(raid, o, outsider).then((b: any) => (b ? "LEAK" : "hidden")).catch((e) => "err " + e.message),
  })));
  const first = ticksSeen[0], last = ticksSeen[ticksSeen.length - 1];
  const tickHz = (last.t - first.t) / ((last.ms - first.ms) / 1000);
  const finalPlayers = await Promise.all(owners.map((o) => dd.fetchPlayer(raid, o)));
  await dd.end(raid);
  mark("undelegated");
  const settled: any = await dd.settle(raid, owners, FEE > 0n ? 1 : 0);
  mark("settled");
  const balances = await Promise.all(owners.map(async (o) => (await dd.base.getTokenAccountBalance(getAssociatedTokenAddressSync(pdas.mint(), o)).catch(() => null))?.value.uiAmountString ?? "0"));
  const log: any = dd.decode("raidLog", (await dd.base.getAccountInfo(pdas.log(raid)))!.data);
  const result = {
    raidId: id.toString(), raid: raid.toBase58(), bagReads, tee: TEE_RPC, walletApprovalsPerHuman: approvals / HUMANS,
    timings, measuredTickHz: +tickHz.toFixed(2), endTick: settled.endedTick,
    poolTotal: settled.poolTotal.toString(), paid: settled.totalPaid.toString(), rolledOver: settled.totalRolledOver.toString(),
    players: owners.map((o, i) => ({ owner: o.toBase58(), bot: settled.botMask & (1 << i) ? true : false, status: ["alive", "dead", "extracted"][finalPlayers[i]?.status ?? 0], cause: finalPlayers[i]?.deathCause, crates: finalPlayers[i]?.cratesOpened, kills: finalPlayers[i]?.kills, tokenBalance: balances[i], txSent: agents[i].stats.sent, txFailed: agents[i].stats.failed, actions: agents[i].stats.actions })),
    kills: log.kills.slice(0, log.killCount), collectorPathSamples: log.pathLen, crateCount: settled.crateCount,
    cratesOpened: settled.crates.slice(0, settled.crateCount).filter((c: any) => c.opened).length,
  };
  console.log(JSON.stringify(result, null, 2));
  fs.mkdirSync(path.join(__dirname, "..", "..", "docs", "raids"), { recursive: true });
  fs.writeFileSync(path.join(__dirname, "..", "..", "docs", "raids", `raid-${id}.json`), JSON.stringify(result, null, 2));
  process.exit(0);
}
main().catch((e) => { console.error(e); process.exit(1); });
