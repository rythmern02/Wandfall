// Spike 2: can a MagicBlock crank call `tick` 10-20x/s inside the rollup?
// Usage: TARGET=er|tee INTERVAL=50 SECONDS=15 npx tsx src/spike2_crank.ts
import { Transaction } from "@solana/web3.js";
import BN from "bn.js";
import { MAGIC_PROGRAM_ID } from "@magicblock-labs/ephemeral-rollups-sdk";
import * as c from "./common";

const TARGET = (process.env.TARGET || "er") as "er" | "tee";
const INTERVAL = +(process.env.INTERVAL || 50);
const SECONDS = +(process.env.SECONDS || 15);
const V = TARGET === "tee" ? c.TEE : c.ER;

async function main() {
  const worldId = Math.floor(Date.now() / 1000);
  const world = c.worldPda(worldId);
  console.log(`[spike2] target=${TARGET} interval=${INTERVAL}ms world=${world.toBase58()}`);
  const vMeta = [{ pubkey: V.validator, isSigner: false, isWritable: false }];
  await c.sendBase([
    await c.program.methods.initWorld(new BN(worldId)).accounts({ payer: c.payer.publicKey }).instruction(),
    await c.program.methods.delegateWorld(new BN(worldId)).accounts({ payer: c.payer.publicKey }).remainingAccounts(vMeta).instruction(),
  ], [c.payer]);
  const conn = TARGET === "tee" ? await c.teeConnection(c.payer) : c.erConnection();
  for (let t = 0; ; t++) {
    const ai = await conn.getAccountInfo(world);
    if (ai && ai.owner.equals(c.PROGRAM_ID)) break;
    if (t > 60) throw new Error("world never appeared on rollup");
    await c.sleep(500);
  }

  const iterations = Math.ceil((SECONDS + 10) * 1000 / INTERVAL);
  const ix = await c.program.methods.scheduleTick(new BN(worldId), new BN(INTERVAL), new BN(iterations))
    .accounts({ magicProgram: MAGIC_PROGRAM_ID, payer: c.payer.publicKey, world, program: c.PROGRAM_ID }).instruction();
  const tx = new Transaction().add(ix);
  tx.feePayer = c.payer.publicKey;
  tx.recentBlockhash = (await conn.getLatestBlockhash()).blockhash;
  tx.sign(c.payer);
  const sig = await conn.sendRawTransaction(tx.serialize(), { skipPreflight: true });
  const st = await conn.confirmTransaction(sig, "confirmed");
  console.log("[spike2] schedule sig", sig, "err", JSON.stringify(st.value.err));
  if (st.value.err) {
    const t = await conn.getTransaction(sig, { maxSupportedTransactionVersion: 0 });
    console.log(t?.meta?.logMessages?.join("\n"));
    process.exit(1);
  }

  // Observe ticks via account subscription (arrival times include network jitter) and slots.
  const obs: { t: number; tick: number; slot: number }[] = [];
  const sub = conn.onAccountChange(world, (ai) => {
    obs.push({ t: performance.now(), tick: Number(ai.data.readBigUInt64LE(16)), slot: Number(ai.data.readBigUInt64LE(16 + 8 + 32)) });
  }, { commitment: "processed" });
  await c.sleep(3000); // warm up
  const a = await conn.getAccountInfo(world);
  const tick0 = Number(a!.data.readBigUInt64LE(16)); const t0 = performance.now();
  await c.sleep(SECONDS * 1000);
  const b = await conn.getAccountInfo(world);
  const tick1 = Number(b!.data.readBigUInt64LE(16)); const t1 = performance.now();
  await conn.removeAccountChangeListener(sub);

  const win = obs.filter((o) => o.t >= t0 && o.t <= t1);
  const gaps = win.slice(1).map((o, i) => o.t - win[i].t);
  const slotGaps = win.slice(1).map((o, i) => o.slot - win[i].slot).filter((g) => g > 0);
  const res = {
    target: TARGET, requestedIntervalMs: INTERVAL, requestedHz: 1000 / INTERVAL,
    measuredHz: +((tick1 - tick0) / ((t1 - t0) / 1000)).toFixed(2),
    ticks: tick1 - tick0, windowS: +((t1 - t0) / 1000).toFixed(1),
    notifications: win.length, notifGapMs: c.stats(gaps), slotGap: c.stats(slotGaps),
  };
  console.log(JSON.stringify(res, null, 2));
  process.exit(0);
}
main().catch((e) => { console.error(e); process.exit(1); });
