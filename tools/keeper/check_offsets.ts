// Verifies the raw byte offsets the Unity client uses against Anchor's decoder (devnet raid 5).
import { DeadDrop, loadKeypair, pdas } from "../sdk";
(async () => {
  const dd = new DeadDrop(loadKeypair(), { quiet: true });
  const raid = pdas.raid(5);
  const d = (await dd.base.getAccountInfo(raid))!.data;
  const r: any = dd.decode("raid", d);
  const ok = (n: string, a: any, b: any) => console.log(n, a, b, String(a) === String(b) ? "OK" : "MISMATCH");
  ok("raid_id", d.readBigUInt64LE(8), r.raidId.toString());
  ok("state", d[49], r.state);
  ok("player_count", d[227], r.playerCount);
  ok("tick", d.readUInt32LE(664), r.tick);
  ok("loot_ready", d[518], r.lootReady ? 1 : 0);
  const owner = r.players[0];
  const p = (await dd.base.getAccountInfo(pdas.player(raid, owner)))!.data;
  const pd: any = dd.decode("playerState", p);
  ok("player.status", p[74], pd.status);
  ok("player.x", p.readInt32LE(75), pd.x);
  ok("player.last_counter", p.readBigUInt64LE(103), pd.lastCounter.toString());
  const c = (await dd.base.getAccountInfo(pdas.config()))!.data;
  const cd: any = dd.decode("config", c);
  ok("config.raids_created", c.readBigUInt64LE(219), cd.raidsCreated.toString());
})();
