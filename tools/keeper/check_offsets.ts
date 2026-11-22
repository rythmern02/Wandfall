// Verifies the raw byte offsets the Unity client uses against Anchor's decoder (devnet raid 5).
import { DeadDrop, loadKeypair, pdas } from "../sdk";
(async () => {
  const dd = new DeadDrop(loadKeypair(), { quiet: true });
  const raid = pdas.raid(5);
  const d = (await dd.base.getAccountInfo(raid))!.data;
  const r: any = dd.decode("raid", d);
  const ok = (n: string, a: any, b: any) => {
    const matches = String(a) === String(b);
    console.log(n, a, b, matches ? "OK" : "MISMATCH");
    if (!matches) process.exitCode = 1;
  };
  ok("raid_id", d.readBigUInt64LE(8), r.raidId.toString());
  ok("mode", d[48], r.mode);
  ok("state", d[49], r.state);
  ok("tick_ms", d.readUInt16LE(83 + 8), r.rules.tickMs);
  ok("exits_open_tick", d.readUInt16LE(83 + 21), r.rules.exitsOpenTick);
  ok("walk_cm_s", d.readUInt16LE(83 + 28), r.rules.walkCmS);
  ok("sprint_cm_s", d.readUInt16LE(83 + 30), r.rules.sprintCmS);
  for (let i = 0; i < r.rules.weapons.length; i++) {
    const start = 83 + 47 + i * 9;
    ok(`spell[${i}].cooldown_ticks`, d[start + 2], r.rules.weapons[i].cooldownTicks);
    ok(`spell[${i}].range_cm`, d.readUInt16LE(start + 3), r.rules.weapons[i].rangeCm);
  }
  ok("crate_count", d[532], r.crateCount);
  ok("crate[0].spawn", d[533], r.crates[0].spawn);
  ok("crate[0].opened", d[534], Number(r.crates[0].opened));
  ok("exits", [...d.subarray(653, 656)], r.exits);
  ok("doors", [...d.subarray(741, 751)], r.doors);
  ok("player_count", d[227], r.playerCount);
  ok("tick", d.readUInt32LE(664), r.tick);
  ok("loot_ready", d[518], r.lootReady ? 1 : 0);
  const owner = r.players[0];
  const p = (await dd.base.getAccountInfo(pdas.player(raid, owner)))!.data;
  const pd: any = dd.decode("playerState", p);
  ok("player.status", p[74], pd.status);
  ok("player.x", p.readInt32LE(75), pd.x);
  ok("player.y", p.readInt32LE(79), pd.y);
  ok("player.aim_x", p.readInt16LE(83), pd.aimX);
  ok("player.aim_y", p.readInt16LE(85), pd.aimY);
  ok("player.weapons", [...p.subarray(89, 91)], pd.weapons);
  ok("player.active", p[91], pd.active);
  ok("player.ammo", [...p.subarray(92, 94)], pd.ammo);
  ok("player.reloading", p[94], Number(pd.reloading));
  ok("player.next_fire", p.readUInt32LE(99), pd.nextFire);
  ok("player.last_counter", p.readBigUInt64LE(103), pd.lastCounter.toString());
  const c = (await dd.base.getAccountInfo(pdas.config()))!.data;
  const cd: any = dd.decode("config", c);
  ok("config.raids_created", c.readBigUInt64LE(219), cd.raidsCreated.toString());
})();
