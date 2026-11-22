// Cancels an empty / under-filled lobby after the lobby timeout. Usage: npx tsx keeper/cancel.ts <raidId>
import { DeadDrop, loadKeypair, pdas } from "../sdk";
(async () => {
  const dd = new DeadDrop(loadKeypair());
  const raid = pdas.raid(BigInt(process.argv[2]));
  await dd.sendBase([await dd.game.methods.cancelRaid().accountsPartial({ raid }).instruction()], [dd.payer], "cancel_raid");
  console.log("cancelled", raid.toBase58());
})().catch((e) => { console.error(String(e.message).split("\n")[0]); process.exit(1); });
