// Spike 5 (onchain half): one wallet approval, then session-key-signed inputs on the TEE rollup.
// The Unity half (SessionWallet in Solana Unity SDK on a phone) needs Unity + a device.
import { Keypair, PublicKey, Transaction, LAMPORTS_PER_SOL } from "@solana/web3.js";
import * as anchor from "@coral-xyz/anchor";
import BN from "bn.js";
import { SessionTokenManager } from "@magicblock-labs/gum-sdk";
import * as c from "./common";

async function main() {
  const worldId = Math.floor(Date.now() / 1000);
  const world = c.worldPda(worldId);
  const wallet = c.loadOrCreateKey("client-3");    // the player's real wallet
  const session = Keypair.generate();              // ephemeral, lives only in app memory
  const stranger = Keypair.generate();
  await c.fund([wallet], 0.05 * LAMPORTS_PER_SOL);
  const vMeta = [{ pubkey: c.TEE.validator, isSigner: false, isWritable: false }];
  await c.sendBase([await c.program.methods.initWorld(new BN(worldId)).accounts({ payer: c.payer.publicKey }).instruction()], [c.payer]);

  // THE one wallet approval: create session token + join (init player) + delegate player, in one tx.
  const stm = new SessionTokenManager(new anchor.Wallet(wallet) as any, c.base);
  const validUntil = new BN(Math.floor(Date.now() / 1000) + 4 * 60 + 60); // raid end + 60 s
  const sessionTx: Transaction = await stm.program.methods
    .createSessionV2(true, validUntil, new BN(0.002 * LAMPORTS_PER_SOL))
    .accounts({ targetProgram: c.PROGRAM_ID, sessionSigner: session.publicKey, feePayer: wallet.publicKey, authority: wallet.publicKey } as any)
    .transaction();
  sessionTx.add(
    await c.program.methods.initPlayer().accounts({ world, owner: wallet.publicKey }).instruction(),
    await c.program.methods.delegatePlayer().accounts({ owner: wallet.publicKey, world }).remainingAccounts(vMeta).instruction(),
  );
  let walletApprovals = 0;
  sessionTx.feePayer = wallet.publicKey;
  sessionTx.recentBlockhash = (await c.base.getLatestBlockhash()).blockhash;
  sessionTx.partialSign(session); walletApprovals++; sessionTx.partialSign(wallet);
  const s1 = await c.base.sendRawTransaction(sessionTx.serialize(), { skipPreflight: true });
  await c.base.confirmTransaction(s1, "confirmed");
  console.log("[spike5] wallet approval tx (session + join + delegate):", s1);
  await c.sendBase([await c.program.methods.delegateWorld(new BN(worldId)).accounts({ payer: c.payer.publicKey }).remainingAccounts(vMeta).instruction()], [c.payer]);

  const [tokenPda] = PublicKey.findProgramAddressSync(
    [Buffer.from("session_token_v2"), c.PROGRAM_ID.toBuffer(), session.publicKey.toBuffer(), wallet.publicKey.toBuffer()], stm.program.programId);
  const conn = await c.teeConnection(session); // TEE auth token signed by the session key: still no wallet popup
  const player = c.playerPda(world, wallet.publicKey);
  for (let t = 0; ; t++) { const ai = await conn.getAccountInfo(player); if (ai && ai.owner.equals(c.PROGRAM_ID)) break; if (t > 60) throw new Error("player not on rollup"); await c.sleep(500); }

  const sendInput = async (signer: Keypair, counter: number, token: PublicKey | null) => {
    const ix = await c.program.methods.inputSession(new BN(counter), 1, 0)
      .accountsPartial({ signer: signer.publicKey, world, player, sessionToken: token }).instruction();
    const tx = new Transaction().add(ix); tx.feePayer = signer.publicKey;
    tx.recentBlockhash = (await conn.getLatestBlockhash()).blockhash; tx.sign(signer);
    const sig = await conn.sendRawTransaction(tx.serialize(), { skipPreflight: true });
    return (await conn.confirmTransaction(sig, "confirmed")).value.err;
  };
  let ok = 0; const N = 50;
  for (let i = 1; i <= N; i++) if (!(await sendInput(session, i, tokenPda))) ok++;
  const strangerErr = await sendInput(stranger, N + 1, tokenPda);            // random key, someone else's token
  const replayErr = await sendInput(session, N, tokenPda);                    // old counter
  const ai = await conn.getAccountInfo(player);
  const res = {
    walletApprovals, sessionSignedInputsOk: `${ok}/${N}`,
    playerX: ai!.data.readInt32LE(8 + 64), counter: Number(ai!.data.readBigUInt64LE(8 + 72)),
    strangerRejected: !!strangerErr, strangerErr, replayRejected: !!replayErr, replayErr,
  };
  console.log(JSON.stringify(res, null, 2));
  process.exit(0);
}
main().catch((e) => { console.error(e); process.exit(1); });
