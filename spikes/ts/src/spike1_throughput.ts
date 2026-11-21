// Spike 1: N clients x R inputs/s through one rollup session. Measures send->confirmed latency.
// Usage: TARGET=er|tee CLIENTS=8 RATE=20 SECONDS=15 npx tsx src/spike1_throughput.ts
import { Connection, Keypair, PublicKey, Transaction } from "@solana/web3.js";
import * as c from "./common";

const TARGET = (process.env.TARGET || "er") as "er" | "tee";
const CLIENTS = +(process.env.CLIENTS || 8);
const RATE = +(process.env.RATE || 20);
const SECONDS = +(process.env.SECONDS || 15);
const V = TARGET === "tee" ? c.TEE : c.ER;

async function main() {
  const worldId = Math.floor(Date.now() / 1000);
  const world = c.worldPda(worldId);
  const clients = Array.from({ length: CLIENTS }, (_, i) => c.loadOrCreateKey(`client-${i}`));
  console.log(`[spike1] target=${TARGET} clients=${CLIENTS} rate=${RATE}/s seconds=${SECONDS} world=${world.toBase58()}`);
  await c.fund(clients);

  // Base layer: create world + players, then delegate all to the chosen validator.
  const vMeta = [{ pubkey: V.validator, isSigner: false, isWritable: false }];
  await c.sendBase([await c.program.methods.initWorld(new (require("bn.js"))(worldId)).accounts({ payer: c.payer.publicKey }).instruction()], [c.payer]);
  for (const k of clients) {
    await c.sendBase([
      await c.program.methods.initPlayer().accounts({ world, owner: k.publicKey }).instruction(),
      await c.program.methods.delegatePlayer().accounts({ owner: k.publicKey, world }).remainingAccounts(vMeta).instruction(),
    ], [k]);
  }
  await c.sendBase([await c.program.methods.delegateWorld(new (require("bn.js"))(worldId)).accounts({ payer: c.payer.publicKey }).remainingAccounts(vMeta).instruction()], [c.payer]);
  console.log("[spike1] delegated; waiting for rollup to see accounts");

  const conns: Connection[] = [];
  for (const k of clients) conns.push(TARGET === "tee" ? await c.teeConnection(k) : c.erConnection());
  for (let t = 0; ; t++) {
    const ai = await conns[0].getAccountInfo(world);
    if (ai && ai.owner.equals(c.PROGRAM_ID)) break;
    if (t > 60) throw new Error("world never appeared on rollup");
    await c.sleep(500);
  }

  // Blockhash per connection, refreshed every 5 s.
  const bh: string[] = await Promise.all(conns.map(async (cn) => (await cn.getLatestBlockhash()).blockhash));
  const bhTimer = setInterval(async () => { for (let i = 0; i < conns.length; i++) try { bh[i] = (await conns[i].getLatestBlockhash()).blockhash; } catch {} }, 5000);

  const confirmMs: number[] = [];
  const sendMs: number[] = [];
  const errors: Record<string, number> = {};
  let sent = 0, confirmed = 0, failed = 0;
  const counters = clients.map(() => 0);
  const subs: Array<[number, number]> = [];
  // Input -> state visible: subscribe to each player account; an input counts as confirmed
  // when the rollup pushes a PlayerState whose counter >= that input's counter.
  const pending: Array<Map<number, number>> = clients.map(() => new Map());
  const stateMs: number[] = [];
  const accSubs: Array<[number, number]> = [];
  clients.forEach((k, i) => {
    const id = conns[i].onAccountChange(c.playerPda(world, k.publicKey), (ai) => {
      const ctr = Number(ai.data.readBigUInt64LE(8 + 32 + 32 + 8));
      const now = performance.now();
      for (const [n, t0] of pending[i]) if (n <= ctr) { stateMs.push(now - t0); pending[i].delete(n); }
    }, { commitment: "processed" });
    accSubs.push([i, id]);
  });
  await c.sleep(1500);

  async function fire(i: number) {
    const k = clients[i];
    const counter = ++counters[i];
    const ix = await c.program.methods.input(new (require("bn.js"))(counter), (counter % 3) - 1, ((counter >> 1) % 3) - 1)
      .accounts({ signer: k.publicKey, world, player: c.playerPda(world, k.publicKey) }).instruction();
    const tx = new Transaction().add(ix);
    tx.feePayer = k.publicKey;
    tx.recentBlockhash = bh[i];
    tx.sign(k);
    const raw = tx.serialize();
    const t0 = performance.now();
    pending[i].set(counter, t0);
    sent++;
    try {
      const sig = await conns[i].sendRawTransaction(raw, { skipPreflight: true });
      sendMs.push(performance.now() - t0);
      if (process.env.SIGWS) {
        const id = conns[i].onSignature(sig, (res) => {
          if (res.err) { failed++; const e = JSON.stringify(res.err); errors[e] = (errors[e] || 0) + 1; }
          else { confirmed++; confirmMs.push(performance.now() - t0); }
        }, "confirmed");
        subs.push([i, id]);
      }
    } catch (e: any) {
      failed++; const m = String(e?.message || e).slice(0, 80); errors[m] = (errors[m] || 0) + 1;
    }
  }

  const start = performance.now();
  const timers = clients.map((_, i) => setTimeout(() => {
    const iv = setInterval(() => fire(i), 1000 / RATE);
    setTimeout(() => clearInterval(iv), SECONDS * 1000);
  }, (i * 1000) / RATE / CLIENTS)); // stagger clients
  await c.sleep(SECONDS * 1000 + 4000);
  clearInterval(bhTimer);
  const elapsed = (performance.now() - start) / 1000;

  // Ground truth: sum of counters on the rollup.
  let onchain = 0;
  for (let i = 0; i < clients.length; i++) {
    const ai = await conns[i].getAccountInfo(c.playerPda(world, clients[i].publicKey));
    if (ai) onchain += Number(ai.data.readBigUInt64LE(8 + 32 + 32 + 8));
  }
  for (const [i, id] of accSubs) conns[i].removeAccountChangeListener(id).catch(() => {});
  const lost = pending.reduce((a, m) => a + m.size, 0);

  const res = {
    target: TARGET, clients: CLIENTS, ratePerClient: RATE, seconds: SECONDS,
    sent, confirmedByWs: confirmed, failed, lastCounterSumOnchain: onchain,
    offeredTps: +(sent / SECONDS).toFixed(1), achievedTps: +(confirmed / SECONDS).toFixed(1),
    inputToStateMs: c.stats(stateMs), statesMissing: lost, sendRttMs: c.stats(sendMs), sigConfirmMs: c.stats(confirmMs), errors, elapsed,
  };
  console.log(JSON.stringify(res, (_, v) => (typeof v === "number" ? Math.round(v * 10) / 10 : v), 2));
  process.exit(0);
}
main().catch((e) => { console.error(e); process.exit(1); });
