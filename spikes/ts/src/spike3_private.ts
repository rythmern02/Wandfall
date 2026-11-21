// Spike 3: private bags on the TEE rollup.
//  - Bags are permissioned (only owner may read). World is public.
//  - `tick` (sent by an outsider, then by a crank) reads all bags and writes only the richest owner.
//  - Check who can read a bag: owner, outsider, no token, base layer. Then commit (extraction reveal).
import { Connection, Keypair, PublicKey, Transaction, TransactionInstruction } from "@solana/web3.js";
import BN from "bn.js";
import { MAGIC_PROGRAM_ID, MAGIC_CONTEXT_ID, PERMISSION_PROGRAM_ID, EPHEMERAL_VAULT_ID, permissionPdaFromAccount, GetCommitmentSignature } from "@magicblock-labs/ephemeral-rollups-sdk";
import * as c from "./common";

const out: Record<string, any> = {};
async function send(conn: Connection, ixs: TransactionInstruction[], signer: Keypair, label: string) {
  const tx = new Transaction().add(...ixs);
  tx.feePayer = signer.publicKey;
  tx.recentBlockhash = (await conn.getLatestBlockhash()).blockhash;
  tx.sign(signer);
  const sig = await conn.sendRawTransaction(tx.serialize(), { skipPreflight: true });
  const st = await conn.confirmTransaction(sig, "confirmed");
  console.log(`[spike3] ${label}: ${st.value.err ? "ERR " + JSON.stringify(st.value.err) : "ok"} ${sig}`);
  if (st.value.err) {
    const t = await conn.getTransaction(sig, { maxSupportedTransactionVersion: 0 }).catch(() => null);
    console.log(t?.meta?.logMessages?.join("\n"));
  }
  return { sig, err: st.value.err };
}
const bagValue = (d: Buffer) => Number(d.readBigUInt64LE(8 + 32 + 32));

async function main() {
  const worldId = Math.floor(Date.now() / 1000);
  const world = c.worldPda(worldId);
  const owners = [0, 1, 2].map((i) => c.loadOrCreateKey(`client-${i}`));
  const outsider = c.loadOrCreateKey("client-7");
  await c.fund([...owners, outsider]);
  const bags = owners.map((o) => c.bagPda(world, o.publicKey));
  const vMeta = [{ pubkey: c.TEE.validator, isSigner: false, isWritable: false }];
  console.log(`[spike3] world=${world.toBase58()} bags=${bags.map((b) => b.toBase58()).join(",")}`);

  await c.sendBase([
    await c.program.methods.initWorld(new BN(worldId)).accounts({ payer: c.payer.publicKey }).instruction(),
  ], [c.payer]);
  for (const o of owners) {
    await c.sendBase([
      await c.program.methods.initBag().accounts({ world, owner: o.publicKey }).instruction(),
      await c.program.methods.delegateBag().accounts({ owner: o.publicKey, world }).remainingAccounts(vMeta).instruction(),
    ], [o]);
  }
  await c.sendBase([await c.program.methods.delegateWorld(new BN(worldId)).accounts({ payer: c.payer.publicKey }).remainingAccounts(vMeta).instruction()], [c.payer]);
  const ownerConns = await Promise.all(owners.map((o) => c.teeConnection(o)));
  const outsiderConn = await c.teeConnection(outsider);
  for (let t = 0; ; t++) {
    const ai = await outsiderConn.getAccountInfo(world);
    if (ai && ai.owner.equals(c.PROGRAM_ID)) break;
    if (t > 60) throw new Error("world never appeared");
    await c.sleep(500);
  }
  await c.sleep(2000);

  // Make bags private (permission: owner only), then set values.
  const values = [100, 500, 250];
  for (let i = 0; i < owners.length; i++) {
    const ix = await c.program.methods.initBagPermission().accountsPartial({
      bag: bags[i], permission: permissionPdaFromAccount(bags[i]), permissionProgram: PERMISSION_PROGRAM_ID,
      ephemeralVault: EPHEMERAL_VAULT_ID, magicProgram: MAGIC_PROGRAM_ID,
    }).instruction();
    await send(ownerConns[i], [ix], owners[i], `permission bag${i}`);
  }
  await c.sleep(1000);
  const setSigs: string[] = [];
  for (let i = 0; i < owners.length; i++) {
    const r = await send(ownerConns[i], [await c.program.methods.setBag(new BN(values[i])).accounts({ owner: owners[i].publicKey, bag: bags[i] }).instruction()], owners[i], `set_bag${i}=${values[i]}`);
    setSigs.push(r.sig);
  }

  // Q1: can an OUTSIDER-signed tick read the private bags and pick the richest?
  const bagMetas = bags.map((b) => ({ pubkey: b, isSigner: false, isWritable: false }));
  const tickIx = await c.program.methods.tick().accounts({ world }).remainingAccounts(bagMetas).instruction();
  const r = await send(outsiderConn, [tickIx], outsider, "tick signed by outsider");
  const w = await outsiderConn.getAccountInfo(world);
  const richest = new PublicKey(w!.data.subarray(24, 56));
  out.outsiderTick = { err: r.err, richest: richest.toBase58(), expected: owners[1].publicKey.toBase58(), correct: richest.equals(owners[1].publicKey) };

  // Q2: same via crank (with bags as accounts).
  await send(ownerConns[0], [await c.program.methods.setBag(new BN(900)).accounts({ owner: owners[0].publicKey, bag: bags[0] }).instruction()], owners[0], "set_bag0=900 (should become richest)");
  const sched = await c.program.methods.scheduleTick(new BN(worldId), new BN(100), new BN(50))
    .accounts({ magicProgram: MAGIC_PROGRAM_ID, payer: c.payer.publicKey, world, program: c.PROGRAM_ID }).remainingAccounts(bagMetas).instruction();
  const payerConn = await c.teeConnection(c.payer);
  const sr = await send(payerConn, [sched], c.payer, "schedule crank tick w/ bags");
  await c.sleep(1500);
  const w2 = await outsiderConn.getAccountInfo(world);
  const richest2 = new PublicKey(w2!.data.subarray(24, 56));
  out.crankTick = { err: sr.err, tick: Number(w2!.data.readBigUInt64LE(16)), richest: richest2.toBase58(), expected: owners[0].publicKey.toBase58(), correct: richest2.equals(owners[0].publicKey) };

  // Q3: who can read bag1?
  const read = async (conn: Connection) => {
    try { const ai = await conn.getAccountInfo(bags[1]); return ai ? { owner: ai.owner.toBase58(), value: ai.data.length >= 80 ? bagValue(ai.data) : `len ${ai.data.length}` } : null; }
    catch (e: any) { return { error: String(e.message || e).slice(0, 120) }; }
  };
  out.readBag1 = {
    owner1_token: await read(ownerConns[1]),
    outsider_token: await read(outsiderConn),
    no_token: await read(new Connection(c.TEE.url, "confirmed")),
    regular_ER: await read(c.erConnection()),
    base_layer: await read(c.base),
  };
  // Q4: can an outsider read the set_bag transaction (instruction data carries the value in this spike)?
  const getTx = async (conn: Connection, sig: string) => {
    try { const t = await conn.getTransaction(sig, { maxSupportedTransactionVersion: 0 }); return t ? { found: true, logs: t.meta?.logMessages?.length } : null; }
    catch (e: any) { return { error: String(e.message || e).slice(0, 120) }; }
  };
  out.readSetBagTx = { owner1: await getTx(ownerConns[1], setSigs[1]), outsider: await getTx(outsiderConn, setSigs[1]) };
  // Q5: can an outsider read the public world? (spectators need this)
  out.outsiderReadsWorld = !!(await outsiderConn.getAccountInfo(world));
  // Q6: extraction reveal: commit bag1 to base, then read it on base.
  const cm = await send(ownerConns[1], [await c.program.methods.commitBag().accountsPartial({ payer: owners[1].publicKey, bag: bags[1], magicProgram: MAGIC_PROGRAM_ID, magicContext: MAGIC_CONTEXT_ID }).instruction()], owners[1], "commit bag1");
  try { out.commitSigOnBase = await GetCommitmentSignature(cm.sig, ownerConns[1]); } catch (e: any) { out.commitSigOnBase = "err " + String(e.message || e).slice(0, 100); }
  await c.sleep(3000);
  out.baseAfterCommit = await read(c.base);
  console.log(JSON.stringify(out, null, 2));
  process.exit(0);
}
main().catch((e) => { console.error(e); process.exit(1); });
