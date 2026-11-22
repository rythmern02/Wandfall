// Spike 5 keeper: lobby for the Unity client running in the Android emulator.
// Funds the Unity wallet (devnet test SOL), waits for it to join, adds one bot (fills the lobby),
// moves the raid to the Private ER, watches the Unity player's inputs, then ends + settles the raid.
// Usage: npx tsx keeper/spike5.ts
import { execSync } from "child_process";
import { LAMPORTS_PER_SOL, PublicKey, SystemProgram } from "@solana/web3.js";
import os from "os";
import { DeadDrop, loadKeypair, pdas, testKey, sleep, RaidState, Mode } from "../sdk";

const ADB = `${os.homedir()}/Library/Android/sdk/platform-tools/adb`;
const logcat = () => { try { return execSync(`${ADB} logcat -d -s Unity:I`, { encoding: "utf8", maxBuffer: 64 << 20 }); } catch { return ""; } };

(async () => {
  const dd = new DeadDrop(loadKeypair());
  const ri = process.argv.indexOf("--resume");
  if (ri > 0) {
    // Resume a raid that is already delegated (e.g. after a failed private setup).
    const id = BigInt(process.argv[ri + 1]);
    const raid = pdas.raid(id);
    const r: any = await dd.fetchRaid(raid);
    const owners: PublicKey[] = r.players.slice(0, r.playerCount);
    if (!r.lootReady) await dd.setupPrivate(raid, owners);
    await dd.start(raid, owners);
    dd.log(`raid #${id} resumed and live`);
    await dd.waitFor(() => dd.fetchRaid(raid), (x: any) => x?.state === RaidState.Ended, "raid end", 330_000, 5000);
    await dd.end(raid);
    await dd.settle(raid, owners);
    dd.log(`raid #${id} settled`);
    process.exit(0);
  }
  execSync(`${ADB} logcat -c`);
  const { id, raid } = await dd.createRaid({ mode: Mode.FreePlay, maxPlayers: 2 });
  dd.log(`lobby #${id} ready. Start spike 5 in the app.`);

  // 1. Fund the Unity wallet when the app logs it.
  let wallet: PublicKey | null = null;
  while (!wallet) {
    const m = logcat().match(/\[Spike5\] wallet ([1-9A-HJ-NP-Za-km-z]{32,44})/);
    if (m) wallet = new PublicKey(m[1]);
    else await sleep(1000);
  }
  dd.log("unity wallet", wallet.toBase58());
  if ((await dd.base.getBalance(wallet)) < 0.03 * LAMPORTS_PER_SOL)
    await dd.sendBase([SystemProgram.transfer({ fromPubkey: dd.payer.publicKey, toPubkey: wallet, lamports: 0.05 * LAMPORTS_PER_SOL })], [dd.payer], "fund unity wallet");
  dd.log("funded 0.05 devnet SOL");

  // 2. Wait for the Unity player to join, then fill the lobby with a bot.
  await dd.waitFor(() => dd.fetchRaid(raid, false), (r: any) => r?.playerCount >= 1, "unity player join", 300_000, 1000);
  dd.log("unity player joined");
  const bot = testKey("bot-0");
  if ((await dd.base.getBalance(bot.publicKey)) < 0.03 * LAMPORTS_PER_SOL)
    await dd.sendBase([SystemProgram.transfer({ fromPubkey: dd.payer.publicKey, toPubkey: bot.publicKey, lamports: 0.05 * LAMPORTS_PER_SOL })], [dd.payer], "fund bot");
  await dd.join(raid, bot, { bot: true, session: false });
  const owners = await dd.lockToLive(raid);

  // 3. Watch the Unity player's input counter on the Private ER.
  const t0 = Date.now();
  let result = "";
  while (!result && Date.now() - t0 < 180_000) {
    const p: any = await dd.fetchPlayer(raid, wallet);
    const m = logcat().match(/\[Spike5\] RESULT (.*)/);
    if (m) result = m[1];
    dd.log(`unity player onchain: counter=${p?.lastCounter?.toString()} x=${p?.x}`);
    await sleep(3000);
  }
  console.log("UNITY RESULT:", result || "(none in 3 min)");

  // 4. Let the raid run out, then end + settle.
  await dd.waitFor(() => dd.fetchRaid(raid), (r: any) => r?.state === RaidState.Ended, "raid end", 300_000, 5000);
  await dd.end(raid);
  await dd.settle(raid, owners);
  dd.log(`raid #${id} settled`);
  process.exit(0);
})().catch((e) => { console.error(e); process.exit(1); });
