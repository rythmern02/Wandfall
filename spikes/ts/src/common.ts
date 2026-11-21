// Shared helpers for Phase 0 spikes. Devnet only.
import * as anchor from "@coral-xyz/anchor";
import { Connection, Keypair, PublicKey, SystemProgram, Transaction, TransactionInstruction, sendAndConfirmTransaction, LAMPORTS_PER_SOL } from "@solana/web3.js";
import { getAuthToken, DELEGATION_PROGRAM_ID } from "@magicblock-labs/ephemeral-rollups-sdk";
import nacl from "tweetnacl";
import fs from "fs";
import os from "os";
import path from "path";
import idl from "../dd_spike.json";

export const BASE_RPC = process.env.BASE_RPC || "https://api.devnet.solana.com";
export const ER = { url: "https://devnet-as.magicblock.app", validator: new PublicKey("MAS1Dt9qreoRMQ14YQuhg8UTZMMzDdKhmkZMECCzk57") };
export const TEE = { url: "https://devnet-tee.magicblock.app", validator: new PublicKey("MTEWGuqxUpYZGFJQcp8tLN7x5v9BSeoFHYWQQ3n3xzo") };
export const ROUTER = "https://devnet-router.magicblock.app";

export const base = new Connection(BASE_RPC, "confirmed");
export const payer = Keypair.fromSecretKey(Uint8Array.from(JSON.parse(fs.readFileSync(
  process.env.PAYER_KEYPAIR || path.join(os.homedir(), ".config/solana/civitas-deployer.json"), "utf8"))));
export const program = new anchor.Program(idl as anchor.Idl, new anchor.AnchorProvider(base, new anchor.Wallet(payer), { commitment: "confirmed" }));
export const PROGRAM_ID = program.programId;

const KEYDIR = path.join(__dirname, "..", ".keys");
export function loadOrCreateKey(name: string): Keypair {
  fs.mkdirSync(KEYDIR, { recursive: true });
  const f = path.join(KEYDIR, `${name}.json`);
  if (fs.existsSync(f)) return Keypair.fromSecretKey(Uint8Array.from(JSON.parse(fs.readFileSync(f, "utf8"))));
  const k = Keypair.generate();
  fs.writeFileSync(f, JSON.stringify(Array.from(k.secretKey)));
  return k;
}

export const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));
export const u64le = (n: number | bigint) => { const b = Buffer.alloc(8); b.writeBigUInt64LE(BigInt(n)); return b; };
export const worldPda = (id: number) => PublicKey.findProgramAddressSync([Buffer.from("world"), u64le(id)], PROGRAM_ID)[0];
export const playerPda = (world: PublicKey, owner: PublicKey) => PublicKey.findProgramAddressSync([Buffer.from("player"), world.toBuffer(), owner.toBuffer()], PROGRAM_ID)[0];
export const bagPda = (world: PublicKey, owner: PublicKey) => PublicKey.findProgramAddressSync([Buffer.from("bag"), world.toBuffer(), owner.toBuffer()], PROGRAM_ID)[0];

/** Top up test keys from the devnet payer so they can pay rent for their PDAs. Devnet test SOL only. */
export async function fund(keys: Keypair[], lamports = 0.02 * LAMPORTS_PER_SOL) {
  const need: TransactionInstruction[] = [];
  for (const k of keys) {
    const bal = await base.getBalance(k.publicKey);
    if (bal < lamports / 2) need.push(SystemProgram.transfer({ fromPubkey: payer.publicKey, toPubkey: k.publicKey, lamports }));
  }
  for (let i = 0; i < need.length; i += 10) {
    await sendAndConfirmTransaction(base, new Transaction().add(...need.slice(i, i + 10)), [payer], { commitment: "confirmed" });
  }
}

export async function sendBase(ixs: TransactionInstruction[], signers: Keypair[]) {
  return sendAndConfirmTransaction(base, new Transaction().add(...ixs), signers, { commitment: "confirmed", skipPreflight: true });
}

export async function isDelegated(pk: PublicKey) {
  const ai = await base.getAccountInfo(pk);
  return !!ai && ai.owner.equals(DELEGATION_PROGRAM_ID);
}

/** Connection to the TEE rollup, authenticated as `kp` (signs a challenge locally, no wallet popup). */
export async function teeConnection(kp: Keypair): Promise<Connection> {
  const { token } = await getAuthToken(TEE.url, kp.publicKey, async (m) => nacl.sign.detached(m, kp.secretKey));
  return new Connection(`${TEE.url}?token=${token}`, { commitment: "confirmed", wsEndpoint: `${TEE.url.replace("https", "wss")}?token=${token}` });
}
export function erConnection(): Connection {
  return new Connection(ER.url, { commitment: "confirmed", wsEndpoint: ER.url.replace("https", "wss") });
}

export function pct(xs: number[], p: number) {
  if (!xs.length) return NaN;
  const s = [...xs].sort((a, b) => a - b);
  return s[Math.min(s.length - 1, Math.floor((p / 100) * s.length))];
}
export function stats(xs: number[]) {
  return { n: xs.length, p50: pct(xs, 50), p90: pct(xs, 90), p99: pct(xs, 99), max: xs.length ? Math.max(...xs) : NaN };
}
