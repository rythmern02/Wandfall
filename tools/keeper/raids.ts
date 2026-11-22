// Lists every raid on devnet with its state (handy when resuming work).
import { DeadDrop, loadKeypair, pdas } from "../sdk";
const NAMES = ["Lobby", "Locking", "Ready", "Live", "Ended", "Settled", "Cancelled"];
(async () => {
  const dd = new DeadDrop(loadKeypair(), { quiet: true });
  const cfg: any = dd.decode("config", (await dd.base.getAccountInfo(pdas.config()))!.data);
  for (let i = 0; i < Number(cfg.raidsCreated); i++) {
    const r: any = await dd.fetchRaid(pdas.raid(i), false);
    if (r?.delegated) { console.log(`#${i} on the Private ER (delegated)`); continue; }
    console.log(`#${i} ${NAMES[r.state]} players=${r.playerCount} pool=${r.poolTotal} paid=${r.totalPaid}`);
  }
})();
