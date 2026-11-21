// Spike 6: VRF requested inside the TEE rollup, callback writes a private account.
import * as anchor from "@coral-xyz/anchor";
import { Connection, PublicKey, Transaction } from "@solana/web3.js";
import BN from "bn.js";
import { MAGIC_PROGRAM_ID, PERMISSION_PROGRAM_ID, EPHEMERAL_VAULT_ID, permissionPdaFromAccount } from "@magicblock-labs/ephemeral-rollups-sdk";
import idl from "../dd_vrf_spike.json";
import * as c from "./common";

const prog = new anchor.Program(idl as anchor.Idl, new anchor.AnchorProvider(c.base, new anchor.Wallet(c.payer), {}));
const EPH_QUEUE = new PublicKey("5hBR571xnXppuCPveTrctfTU7tJLSN94nq7kv7FRK5Tc");
const QUEUE = new PublicKey("Cuj97ggrhhidhbu39TijNVqE74xvKJ69gDervRUXAxGh");

async function sendTo(conn: Connection, ixs: any[], label: string) {
  const tx = new Transaction().add(...ixs); tx.feePayer = c.payer.publicKey;
  tx.recentBlockhash = (await conn.getLatestBlockhash()).blockhash; tx.sign(c.payer);
  const sig = await conn.sendRawTransaction(tx.serialize(), { skipPreflight: true });
  const st = await conn.confirmTransaction(sig, "confirmed");
  console.log(`[spike6] ${label}: ${st.value.err ? "ERR " + JSON.stringify(st.value.err) : "ok"} ${sig}`);
  if (st.value.err) console.log((await conn.getTransaction(sig, { maxSupportedTransactionVersion: 0 }))?.meta?.logMessages?.join("\n"));
  return st.value.err;
}
(async () => {
  const id = Math.floor(Date.now() / 1000);
  const secret = PublicKey.findProgramAddressSync([Buffer.from("secret"), c.u64le(id)], prog.programId)[0];
  await c.sendBase([
    await prog.methods.initSecret(new BN(id)).accounts({ payer: c.payer.publicKey }).instruction(),
    await prog.methods.delegateSecret(new BN(id)).accounts({ payer: c.payer.publicKey }).remainingAccounts([{ pubkey: (process.env.TARGET === 'er' ? c.ER : c.TEE).validator, isSigner: false, isWritable: false }]).instruction(),
  ], [c.payer]);
  const tee = process.env.TARGET === 'er' ? c.erConnection() : await c.teeConnection(c.payer);
  const outsider = await c.teeConnection(c.loadOrCreateKey("client-7"));
  for (let t = 0; ; t++) { const ai = await tee.getAccountInfo(secret); if (ai?.owner.equals(prog.programId)) break; if (t > 60) throw "no"; await c.sleep(500); }
  if (process.env.TARGET !== 'er') await sendTo(tee, [await prog.methods.makePrivate().accountsPartial({ secret, permission: permissionPdaFromAccount(secret), permissionProgram: PERMISSION_PROGRAM_ID, ephemeralVault: EPHEMERAL_VAULT_ID, magicProgram: MAGIC_PROGRAM_ID }).instruction()], "make private");
  const res: any = {};
  for (const [name, q] of [["ephemeral_queue", EPH_QUEUE]] as const) {
    const t0 = Date.now();
    const err = await sendTo(tee, [await prog.methods.request(7).accountsPartial({ payer: c.payer.publicKey, secret, oracleQueue: q, slotHashes: new PublicKey("SysvarS1otHashes111111111111111111111111111") }).instruction()], `request via ${name}`);
    let filled = 0, seed = "";
    for (let i = 0; i < 120 && !err; i++) {
      const ai = await tee.getAccountInfo(secret);
      const f = ai!.data[8 + 8 + 32];
      if (f > (res.lastFilled ?? 0)) { filled = f; seed = Buffer.from(ai!.data.subarray(49, 81)).toString("hex"); break; }
      await c.sleep(500);
    }
    res[name] = { requestErr: err, callbackArrived: filled > (res.lastFilled ?? 0), ms: Date.now() - t0, seedPrefix: seed.slice(0, 16) };
    if (filled) res.lastFilled = filled;
  }
  res.outsiderRead = await outsider.getAccountInfo(secret).then((a) => (a ? "VISIBLE" : null)).catch((e) => "err " + e.message);
  console.log(JSON.stringify(res, null, 2));
  process.exit(0);
})().catch((e) => { console.error(e); process.exit(1); });
