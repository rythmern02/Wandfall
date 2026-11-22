// Dead Drop TypeScript SDK: PDAs, connections, and the full raid lifecycle.
// Used by the keeper, bots, load test and devnet tests. Devnet only.
import * as anchor from "@coral-xyz/anchor";
import BN from "bn.js";
import {
  Connection, Keypair, PublicKey, SystemProgram, Transaction, TransactionInstruction, ComputeBudgetProgram, LAMPORTS_PER_SOL,
} from "@solana/web3.js";
import { getAssociatedTokenAddressSync, TOKEN_PROGRAM_ID, ASSOCIATED_TOKEN_PROGRAM_ID } from "@solana/spl-token";
import {
  getAuthToken, permissionPdaFromAccount, MAGIC_PROGRAM_ID, MAGIC_CONTEXT_ID, PERMISSION_PROGRAM_ID, EPHEMERAL_VAULT_ID, DELEGATION_PROGRAM_ID,
} from "@magicblock-labs/ephemeral-rollups-sdk";
import { SessionTokenManager } from "@magicblock-labs/gum-sdk";
import nacl from "tweetnacl";
import fs from "fs";
import os from "os";
import path from "path";
import gameIdl from "./idl/dead_drop_game.json";
import vaultIdl from "./idl/dead_drop_vault.json";

export const BASE_RPC = process.env.BASE_RPC || "https://api.devnet.solana.com";
export const TEE_RPC = process.env.TEE_RPC || "https://devnet-tee.magicblock.app";
export const TEE_VALIDATOR = new PublicKey(process.env.TEE_VALIDATOR || "MTEWGuqxUpYZGFJQcp8tLN7x5v9BSeoFHYWQQ3n3xzo");
export const GAME_ID = new PublicKey((gameIdl as any).address);
export const VAULT_ID = new PublicKey((vaultIdl as any).address);
export const VRF_PROGRAM = new PublicKey("Vrf1RNUjXmQGjmQrQLvJHs9SNkvDJEsRVFPkfSQUwGz");
export const VRF_BASE_QUEUE = new PublicKey("Cuj97ggrhhidhbu39TijNVqE74xvKJ69gDervRUXAxGh");
export const VRF_EPH_QUEUE = new PublicKey("5hBR571xnXppuCPveTrctfTU7tJLSN94nq7kv7FRK5Tc");
export const SLOT_HASHES = new PublicKey("SysvarS1otHashes111111111111111111111111111");
export const NONE = 255;

export const RaidState = { Lobby: 0, Locking: 1, Ready: 2, Live: 3, Ended: 4, Settled: 5, Cancelled: 6 } as const;
export const Mode = { FreePlay: 0, Private: 1 } as const;

export const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));
const u64 = (n: number | bigint) => { const b = Buffer.alloc(8); b.writeBigUInt64LE(BigInt(n)); return b; };
const pda = (seeds: (Buffer | Uint8Array)[], prog = GAME_ID) => PublicKey.findProgramAddressSync(seeds, prog)[0];

export const pdas = {
  config: () => pda([Buffer.from("config")]),
  raid: (id: number | bigint) => pda([Buffer.from("raid"), u64(id)]),
  log: (raid: PublicKey) => pda([Buffer.from("raid_log"), raid.toBuffer()]),
  secret: (raid: PublicKey) => pda([Buffer.from("raid_secret"), raid.toBuffer()]),
  player: (raid: PublicKey, owner: PublicKey) => pda([Buffer.from("player"), raid.toBuffer(), owner.toBuffer()]),
  bag: (raid: PublicKey, owner: PublicKey) => pda([Buffer.from("bag"), raid.toBuffer(), owner.toBuffer()]),
  pouch: (raid: PublicKey, owner: PublicKey, k: number) => pda([Buffer.from("pouch"), raid.toBuffer(), owner.toBuffer(), Buffer.from([k])]),
  vaultAuthority: () => pda([Buffer.from("vault_authority")]),
  programIdentity: () => pda([Buffer.from("identity")]),
  vaultState: () => pda([Buffer.from("vault_state")], VAULT_ID),
  vaultTokens: () => pda([Buffer.from("vault_tokens")], VAULT_ID),
  mint: () => pda([Buffer.from("mint")], VAULT_ID),
  pot: (raid: PublicKey) => pda([Buffer.from("pot"), raid.toBuffer()], VAULT_ID),
  rollover: (level: number) => pda([Buffer.from("rollover"), Buffer.from([level])], VAULT_ID),
  faucet: (user: PublicKey) => pda([Buffer.from("faucet"), user.toBuffer()], VAULT_ID),
};

export function loadKeypair(p = process.env.PAYER_KEYPAIR || path.join(os.homedir(), ".config/solana/civitas-deployer.json")): Keypair {
  return Keypair.fromSecretKey(Uint8Array.from(JSON.parse(fs.readFileSync(p.replace(/^~/, os.homedir()), "utf8"))));
}
const KEYDIR = path.join(__dirname, "..", ".keys");
/** Test keys for bots / simulated players. Gitignored. Devnet only. */
export function testKey(name: string): Keypair {
  fs.mkdirSync(KEYDIR, { recursive: true });
  const f = path.join(KEYDIR, `${name}.json`);
  if (fs.existsSync(f)) return Keypair.fromSecretKey(Uint8Array.from(JSON.parse(fs.readFileSync(f, "utf8"))));
  const k = Keypair.generate();
  fs.writeFileSync(f, JSON.stringify(Array.from(k.secretKey)));
  return k;
}

/** A connection to the Private ER authenticated as `kp` (challenge signed locally, no wallet popup). */
export async function teeConnection(kp: Keypair): Promise<Connection> {
  const { token } = await getAuthToken(TEE_RPC, kp.publicKey, async (m) => nacl.sign.detached(m, kp.secretKey));
  return new Connection(`${TEE_RPC}?token=${token}`, { commitment: "confirmed", wsEndpoint: `${TEE_RPC.replace("https", "wss")}?token=${token}` });
}

export class DeadDrop {
  base: Connection;
  game: anchor.Program;
  vault: anchor.Program;
  private tees = new Map<string, Connection>();
  log: (...a: any[]) => void;

  constructor(public payer: Keypair, opts: { quiet?: boolean } = {}) {
    this.base = new Connection(BASE_RPC, "confirmed");
    const provider = new anchor.AnchorProvider(this.base, new anchor.Wallet(payer), { commitment: "confirmed" });
    this.game = new anchor.Program(gameIdl as anchor.Idl, provider);
    this.vault = new anchor.Program(vaultIdl as anchor.Idl, provider);
    this.log = opts.quiet ? () => {} : (...a) => console.log("[dd]", ...a);
  }

  async tee(kp: Keypair = this.payer): Promise<Connection> {
    const k = kp.publicKey.toBase58();
    if (!this.tees.has(k)) this.tees.set(k, await teeConnection(kp));
    return this.tees.get(k)!;
  }

  // ---------------------------------------------------------------- sending

  async send(conn: Connection, ixs: TransactionInstruction[], signers: Keypair[], label = "tx", cu?: number): Promise<string> {
    const tx = new Transaction();
    if (cu) tx.add(ComputeBudgetProgram.setComputeUnitLimit({ units: cu }));
    tx.add(...ixs);
    tx.feePayer = signers[0].publicKey;
    tx.recentBlockhash = (await conn.getLatestBlockhash()).blockhash;
    tx.sign(...signers);
    const sig = await conn.sendRawTransaction(tx.serialize(), { skipPreflight: true });
    const st = await conn.confirmTransaction(sig, "confirmed");
    if (st.value.err) {
      const t = await conn.getTransaction(sig, { maxSupportedTransactionVersion: 0, commitment: "confirmed" }).catch(() => null);
      throw new Error(`${label} failed ${JSON.stringify(st.value.err)} ${sig}\n${(t?.meta?.logMessages || []).slice(-12).join("\n")}`);
    }
    return sig;
  }
  sendBase(ixs: TransactionInstruction[], signers: Keypair[] = [this.payer], label = "base", cu?: number) { return this.send(this.base, ixs, signers, label, cu); }
  /** Sends to the Private ER. Retries "illegally used as writable": right after delegation the rollup can take a
   *  few seconds to treat newly delegated accounts as writable (MagicBlock: wait ~3 s after delegating). */
  async sendTee(ixs: TransactionInstruction[], signer: Keypair = this.payer, label = "tee", cu?: number) {
    for (let attempt = 0; ; attempt++) {
      try { return await this.send(await this.tee(signer), ixs, [signer], label, cu); }
      catch (e: any) {
        if (attempt < 5 && /illegally used as writable|InvalidWritableAccount/.test(String(e.message))) { this.log(`${label}: rollup not ready, retrying`); await sleep(2000); continue; }
        throw e;
      }
    }
  }

  // ---------------------------------------------------------------- reading

  decode(name: string, data: Buffer) { return this.game.coder.accounts.decode(name, data); }
  async fetchRaid(raid: PublicKey, onTee = true): Promise<any> {
    const conn = onTee ? await this.tee() : this.base;
    const ai = await conn.getAccountInfo(raid);
    if (!ai) return null;
    if (ai.owner.equals(DELEGATION_PROGRAM_ID)) return { delegated: true };
    return this.decode("raid", ai.data);
  }
  async fetchPlayer(raid: PublicKey, owner: PublicKey, onTee = true) {
    const ai = await (onTee ? await this.tee() : this.base).getAccountInfo(pdas.player(raid, owner));
    return ai && ai.owner.equals(GAME_ID) ? this.decode("playerState", ai.data) : null;
  }
  /** Bags are private: readable only with the owner's token or their session key's token. */
  async fetchOwnBag(raid: PublicKey, owner: PublicKey, reader: Keypair) {
    const ai = await (await this.tee(reader)).getAccountInfo(pdas.bag(raid, owner));
    return ai ? this.decode("bag", ai.data) : null;
  }
  async waitFor<T>(f: () => Promise<T>, ok: (v: T) => boolean, what: string, timeoutMs = 90_000, everyMs = 1000): Promise<T> {
    const t0 = Date.now();
    for (;;) {
      const v = await f().catch(() => undefined as any);
      if (v !== undefined && ok(v)) return v;
      if (Date.now() - t0 > timeoutMs) throw new Error(`timeout waiting for ${what}`);
      await sleep(everyMs);
    }
  }

  // ---------------------------------------------------------------- one-time setup (admin)

  async setup(faucetAmount = 1_000_000_000n, cooldownS = 60) {
    if (!(await this.base.getAccountInfo(pdas.vaultState()))) {
      await this.sendBase([await this.vault.methods.initVault(pdas.vaultAuthority(), new BN(faucetAmount.toString()), new BN(cooldownS))
        .accountsPartial({ admin: this.payer.publicKey, state: pdas.vaultState(), mint: pdas.mint(), vaultTokens: pdas.vaultTokens() }).instruction()], [this.payer], "init_vault");
      this.log("vault ready", pdas.vaultState().toBase58(), "mint", pdas.mint().toBase58());
    }
    if (!(await this.base.getAccountInfo(pdas.config()))) {
      await this.sendBase([await this.game.methods.initConfig(TEE_VALIDATOR).accountsPartial({ admin: this.payer.publicKey, config: pdas.config() }).instruction()], [this.payer], "init_config");
      this.log("config ready", pdas.config().toBase58());
    }
  }

  faucetIx(user: PublicKey) {
    return this.vault.methods.faucet().accountsPartial({
      user, state: pdas.vaultState(), mint: pdas.mint(), userAta: getAssociatedTokenAddressSync(pdas.mint(), user), record: pdas.faucet(user),
    }).instruction();
  }

  /** Admin tops up the Free Play reserve with test tokens from the faucet. */
  async fundReserve(amount: bigint) {
    const ata = getAssociatedTokenAddressSync(pdas.mint(), this.payer.publicKey);
    await this.sendBase([await this.faucetIx(this.payer.publicKey)], [this.payer], "faucet").catch((e) => this.log("faucet skipped:", String(e.message).split("\n")[0]));
    await this.sendBase([await this.vault.methods.fundReserve(new BN(amount.toString())).accountsPartial({
      funder: this.payer.publicKey, state: pdas.vaultState(), funderAta: ata, vaultTokens: pdas.vaultTokens(),
    }).instruction()], [this.payer], "fund_reserve");
  }

  // ---------------------------------------------------------------- lobby

  async createRaid(opts: { mode?: number; fee?: bigint; maxPlayers?: number; collector?: boolean; stormPct?: number; host?: Keypair } = {}) {
    const host = opts.host || this.payer;
    const cfg: any = this.game.coder.accounts.decode("config", (await this.base.getAccountInfo(pdas.config()))!.data);
    const id = BigInt(cfg.raidsCreated.toString());
    const raid = pdas.raid(id);
    await this.sendBase([await this.game.methods.createRaid(new BN(id.toString()), opts.mode ?? Mode.FreePlay, new BN((opts.fee ?? 0n).toString()), opts.maxPlayers ?? 8, opts.collector ?? true, opts.stormPct ?? 100)
      .accountsPartial({
        host: host.publicKey, config: pdas.config(), raid, raidLog: pdas.log(raid), secret: pdas.secret(raid),
        vaultAuthority: pdas.vaultAuthority(), vaultState: pdas.vaultState(), pot: pdas.pot(raid), rollover: pdas.rollover(opts.fee ? 1 : 0),
        vaultProgram: VAULT_ID,
      }).instruction()], [host], "create_raid");
    this.log("raid", id.toString(), raid.toBase58());
    return { id, raid };
  }

  /** The player's ONE wallet approval: session key + join, in one transaction. */
  async joinIxs(raid: PublicKey, owner: PublicKey, session: Keypair | null, isBot = false, validForS = 6 * 60, fee = 0n): Promise<TransactionInstruction[]> {
    const ixs: TransactionInstruction[] = [];
    if (session) {
      const stm = new SessionTokenManager({ publicKey: owner } as any, this.base);
      ixs.push(await stm.program.methods.createSessionV2(true, new BN(Math.floor(Date.now() / 1000) + validForS), new BN(0.003 * LAMPORTS_PER_SOL))
        .accounts({ targetProgram: GAME_ID, sessionSigner: session.publicKey, feePayer: owner, authority: owner } as any).instruction());
    }
    ixs.push(await this.game.methods.joinRaid(isBot, session ? session.publicKey : PublicKey.default).accountsPartial({
      owner, raid, config: pdas.config(), player: pdas.player(raid, owner), bag: pdas.bag(raid, owner),
      pouch0: pdas.pouch(raid, owner, 0), pouch1: pdas.pouch(raid, owner, 1),
      ...(fee > 0n
        ? { vaultAuthority: pdas.vaultAuthority(), vaultState: pdas.vaultState(), pot: pdas.pot(raid), ownerAta: getAssociatedTokenAddressSync(pdas.mint(), owner), vaultTokens: pdas.vaultTokens(), tokenProgram: TOKEN_PROGRAM_ID, vaultProgram: VAULT_ID }
        : { vaultAuthority: null, vaultState: null, pot: null, ownerAta: null, vaultTokens: null, tokenProgram: null, vaultProgram: null }),
    }).instruction());
    return ixs;
  }

  sessionTokenPda(owner: PublicKey, session: PublicKey) {
    return PublicKey.findProgramAddressSync([Buffer.from("session_token_v2"), GAME_ID.toBuffer(), session.toBuffer(), owner.toBuffer()],
      new PublicKey("KeyspM2ssCJbqUhQ4k7sveSiY4WjnYsrXkC8oDbwde5"))[0];
  }

  async join(raid: PublicKey, owner: Keypair, opts: { bot?: boolean; session?: boolean; fee?: bigint } = {}) {
    const session = opts.session === false ? null : Keypair.generate();
    const signers = session ? [owner, session] : [owner];
    if (opts.fee) {
      // Devnet test tokens for the entry fee (separate step; a real player already holds tokens).
      const ata = getAssociatedTokenAddressSync(pdas.mint(), owner.publicKey);
      const bal = await this.base.getTokenAccountBalance(ata).then((b) => BigInt(b.value.amount)).catch(() => 0n);
      if (bal < opts.fee) await this.sendBase([await this.faucetIx(owner.publicKey)], [owner], "faucet");
    }
    await this.sendBase(await this.joinIxs(raid, owner.publicKey, session, !!opts.bot, 6 * 60, opts.fee ?? 0n), signers, "join_raid");
    return session;
  }

  async lock(raid: PublicKey, level = 0) {
    await this.sendBase([await this.game.methods.lockRaid(Math.floor(Math.random() * 255)).accountsPartial({
      payer: this.payer.publicKey, raid, vaultAuthority: pdas.vaultAuthority(), vaultState: pdas.vaultState(), pot: pdas.pot(raid),
      rollover: pdas.rollover(level), vaultProgram: VAULT_ID, oracleQueue: VRF_BASE_QUEUE, slotHashes: SLOT_HASHES,
      programIdentity: pdas.programIdentity(), vrfProgram: VRF_PROGRAM, systemProgram: SystemProgram.programId,
    }).instruction()], [this.payer], "lock_raid");
    return this.waitFor(() => this.fetchRaid(raid, false), (r: any) => r?.state === RaidState.Ready, "public VRF (on_lock_vrf)", 60_000);
  }

  // ---------------------------------------------------------------- delegation + private setup

  async delegate(raid: PublicKey) {
    const r: any = await this.fetchRaid(raid, false);
    const owners: PublicKey[] = r.players.slice(0, r.playerCount);
    for (const owner of owners) {
      await this.sendBase([await this.game.methods.delegatePlayer().accountsPartial({
        payer: this.payer.publicKey, raid, config: pdas.config(), owner, validator: TEE_VALIDATOR,
        player: pdas.player(raid, owner), bag: pdas.bag(raid, owner), pouch0: pdas.pouch(raid, owner, 0), pouch1: pdas.pouch(raid, owner, 1),
      }).instruction()], [this.payer], "delegate_player", 400_000);
    }
    await this.sendBase([await this.game.methods.delegateRaid().accountsPartial({
      payer: this.payer.publicKey, config: pdas.config(), raid, raidLog: pdas.log(raid), secret: pdas.secret(raid), validator: TEE_VALIDATOR,
    }).instruction()], [this.payer], "delegate_raid", 400_000);
    await this.waitFor(() => this.fetchRaid(raid), (x: any) => x && !x.delegated && x.state === RaidState.Ready, "raid on the Private ER");
    await sleep(3000); // MagicBlock: let delegation settle before writing on the rollup
    return owners;
  }

  async setupPrivate(raid: PublicKey, owners: PublicKey[]) {
    for (const owner of owners) {
      const bag = pdas.bag(raid, owner), p0 = pdas.pouch(raid, owner, 0), p1 = pdas.pouch(raid, owner, 1);
      await this.sendTee([await this.game.methods.setupPrivacy().accountsPartial({
        raid, player: pdas.player(raid, owner), bag, pouch0: p0, pouch1: p1,
        bagPermission: permissionPdaFromAccount(bag), pouch0Permission: permissionPdaFromAccount(p0), pouch1Permission: permissionPdaFromAccount(p1),
        permissionProgram: PERMISSION_PROGRAM_ID, ephemeralVault: EPHEMERAL_VAULT_ID, magicProgram: MAGIC_PROGRAM_ID,
      }).instruction()], this.payer, "setup_privacy", 400_000);
    }
    const secret = pdas.secret(raid);
    await this.sendTee([await this.game.methods.setupSecretPrivacy().accountsPartial({
      raid, secret, permission: permissionPdaFromAccount(secret), permissionProgram: PERMISSION_PROGRAM_ID, ephemeralVault: EPHEMERAL_VAULT_ID, magicProgram: MAGIC_PROGRAM_ID,
    }).instruction()], this.payer, "setup_secret_privacy");
    await this.sendTee([await this.game.methods.requestLoot(Math.floor(Math.random() * 255)).accountsPartial({
      payer: this.payer.publicKey, raid, secret, oracleQueue: VRF_EPH_QUEUE, slotHashes: SLOT_HASHES,
      programIdentity: pdas.programIdentity(), vrfProgram: VRF_PROGRAM, systemProgram: SystemProgram.programId,
    }).instruction()], this.payer, "request_loot");
    await this.waitFor(() => this.fetchRaid(raid), (x: any) => x?.lootReady, "private VRF (on_loot_vrf)", 60_000, 300);
  }

  async start(raid: PublicKey, owners: PublicKey[]) {
    await this.sendTee([await this.game.methods.startRaid().accountsPartial({ raid })
      .remainingAccounts(owners.map((o) => ({ pubkey: pdas.player(raid, o), isSigner: false, isWritable: true }))).instruction()], this.payer, "start_raid", 600_000);
    await this.sendTee([await this.game.methods.scheduleTick().accountsPartial({ payer: this.payer.publicKey, magicProgram: MAGIC_PROGRAM_ID, raid, raidLog: pdas.log(raid) })
      .remainingAccounts([
        ...owners.map((o) => ({ pubkey: pdas.player(raid, o), isSigner: false, isWritable: true })),
        ...owners.map((o) => ({ pubkey: pdas.bag(raid, o), isSigner: false, isWritable: false })),
      ]).instruction()], this.payer, "schedule_tick");
    this.log("raid live, tick crank scheduled");
  }

  /** Everything from lock to drop. */
  async lockToLive(raid: PublicKey, level = 0) {
    await this.lock(raid, level);
    this.log("locked (public VRF arrived)");
    const owners = await this.delegate(raid);
    this.log("delegated to Private ER", TEE_VALIDATOR.toBase58());
    await this.setupPrivate(raid, owners);
    this.log("bags private, crate contents drawn (private VRF)");
    await this.start(raid, owners);
    return owners;
  }

  // ---------------------------------------------------------------- end + settle

  async end(raid: PublicKey) {
    const r: any = await this.fetchRaid(raid);
    const owners: PublicKey[] = r.players.slice(0, r.playerCount);
    for (const owner of owners) {
      const bag = pdas.bag(raid, owner), p0 = pdas.pouch(raid, owner, 0), p1 = pdas.pouch(raid, owner, 1);
      await this.sendTee([await this.game.methods.endRaidPlayer().accountsPartial({
        payer: this.payer.publicKey, raid, player: pdas.player(raid, owner), bag, pouch0: p0, pouch1: p1,
        bagPermission: permissionPdaFromAccount(bag), pouch0Permission: permissionPdaFromAccount(p0), pouch1Permission: permissionPdaFromAccount(p1),
        permissionProgram: PERMISSION_PROGRAM_ID, ephemeralVault: EPHEMERAL_VAULT_ID, magicProgram: MAGIC_PROGRAM_ID, magicContext: MAGIC_CONTEXT_ID,
      }).instruction()], this.payer, "end_raid_player", 400_000);
    }
    const secret = pdas.secret(raid);
    await this.sendTee([await this.game.methods.endRaid().accountsPartial({
      payer: this.payer.publicKey, raid, raidLog: pdas.log(raid), secret, secretPermission: permissionPdaFromAccount(secret),
      permissionProgram: PERMISSION_PROGRAM_ID, ephemeralVault: EPHEMERAL_VAULT_ID, magicProgram: MAGIC_PROGRAM_ID, magicContext: MAGIC_CONTEXT_ID,
    }).instruction()], this.payer, "end_raid", 400_000);
    await this.waitFor(() => this.fetchRaid(raid, false), (x: any) => x && !x.delegated, "raid back on Solana", 120_000, 2000);
    return owners;
  }

  async settle(raid: PublicKey, owners: PublicKey[], level = 0) {
    for (const owner of owners) {
      const p: any = await this.fetchPlayer(raid, owner, false);
      if (p?.settled) continue;
      await this.sendBase([await this.game.methods.settlePlayer().accountsPartial({
        payer: this.payer.publicKey, raid, player: pdas.player(raid, owner), bag: pdas.bag(raid, owner), owner, mint: pdas.mint(),
        ownerAta: getAssociatedTokenAddressSync(pdas.mint(), owner), vaultAuthority: pdas.vaultAuthority(), vaultState: pdas.vaultState(),
        pot: pdas.pot(raid), vaultTokens: pdas.vaultTokens(), vaultProgram: VAULT_ID, tokenProgram: TOKEN_PROGRAM_ID,
        associatedTokenProgram: ASSOCIATED_TOKEN_PROGRAM_ID, systemProgram: SystemProgram.programId,
      }).instruction()], [this.payer], "settle_player");
    }
    await this.sendBase([await this.game.methods.finalizeRaid().accountsPartial({
      raid, vaultAuthority: pdas.vaultAuthority(), vaultState: pdas.vaultState(), pot: pdas.pot(raid), rollover: pdas.rollover(level), vaultProgram: VAULT_ID,
    }).instruction()], [this.payer], "finalize_raid");
    return this.fetchRaid(raid, false);
  }

  // ---------------------------------------------------------------- in-raid instruction builders (session-signed)

  private act(signer: PublicKey, raid: PublicKey, owner: PublicKey, session: boolean) {
    return { signer, raid, player: pdas.player(raid, owner), sessionToken: session ? this.sessionTokenPda(owner, signer) : null };
  }
  inputIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, a: { tick: number; counter: number; mx: number; my: number; sprint: boolean; aimX: number; aimY: number }) {
    return this.game.methods.input(a.tick, new BN(a.counter), a.mx, a.my, a.sprint, a.aimX, a.aimY).accountsPartial(this.act(signer, raid, owner, !signer.equals(owner))).instruction();
  }
  fireIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, target: PublicKey | null, fireTick: number, aimX: number, aimY: number) {
    return this.game.methods.fire(fireTick, aimX, aimY).accountsPartial({ ...this.act(signer, raid, owner, !signer.equals(owner)), raidLog: pdas.log(raid), target: target ? pdas.player(raid, target) : null }).instruction();
  }
  startOpenIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, crate: number) {
    return this.game.methods.startOpen(crate).accountsPartial(this.act(signer, raid, owner, !signer.equals(owner))).instruction();
  }
  finishOpenIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, pouchK = 0) {
    return this.game.methods.finishOpen(pouchK).accountsPartial({ ...this.act(signer, raid, owner, !signer.equals(owner)), secret: pdas.secret(raid), bag: pdas.bag(raid, owner), pouch: pdas.pouch(raid, owner, pouchK) }).instruction();
  }
  startExtractIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, k: number) {
    return this.game.methods.startExtract(k).accountsPartial(this.act(signer, raid, owner, !signer.equals(owner))).instruction();
  }
  extractIx(raid: PublicKey, owner: PublicKey, signer: PublicKey) {
    return this.game.methods.extract().accountsPartial({ ...this.act(signer, raid, owner, !signer.equals(owner)), bag: pdas.bag(raid, owner), magicProgram: MAGIC_PROGRAM_ID, magicContext: MAGIC_CONTEXT_ID }).instruction();
  }
  toggleDoorIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, door: number) {
    return this.game.methods.toggleDoor(door).accountsPartial(this.act(signer, raid, owner, !signer.equals(owner))).instruction();
  }
  useItemIx(raid: PublicKey, owner: PublicKey, signer: PublicKey, slot: number) {
    return this.game.methods.useItem(slot).accountsPartial({ ...this.act(signer, raid, owner, !signer.equals(owner)), bag: pdas.bag(raid, owner) }).instruction();
  }
}
