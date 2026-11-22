// Verifies Unity's raw account offsets against Anchor's decoder (devnet settled raid).
import { DeadDrop, loadKeypair, pdas } from "../sdk";
(async () => {
  const dd = new DeadDrop(loadKeypair(), { quiet: true });
  const raid = pdas.raid(Number(process.argv[2] ?? 5));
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
  ok("storm_warn_ticks", d.readUInt16LE(83 + 17), r.rules.stormWarnTicks);
  ok("collector_lock_ticks", d[83 + 92], r.rules.collectorLockTicks);
  ok("walk_cm_s", d.readUInt16LE(83 + 28), r.rules.walkCmS);
  ok("sprint_cm_s", d.readUInt16LE(83 + 30), r.rules.sprintCmS);
  ok("raid_end_tick", d.readUInt16LE(83 + 23), r.rules.raidEndTick);
  ok("crate_open_ticks", d[83 + 33], r.rules.crateOpenTicks);
  ok("extract_ticks", d[83 + 34], r.rules.extractTicks);
  ok("interact_cm", d.readUInt16LE(83 + 35), r.rules.interactCm);
  ok("exit_radius_cm", d.readUInt16LE(83 + 37), r.rules.exitRadiusCm);
  for (let i = 0; i < r.rules.weapons.length; i++) {
    const start = 83 + 47 + i * 9;
    ok(`spell[${i}].cooldown_ticks`, d[start + 2], r.rules.weapons[i].cooldownTicks);
    ok(`spell[${i}].range_cm`, d.readUInt16LE(start + 3), r.rules.weapons[i].rangeCm);
  }
  ok("crate_count", d[532], r.crateCount);
  ok("points_mode", d[531], Number(r.pointsMode));
  ok("crate[0].spawn", d[533], r.crates[0].spawn);
  ok("crate[0].opened", d[534], Number(r.crates[0].opened));
  ok("exits", [...d.subarray(653, 656)], r.exits);
  ok("doors", [...d.subarray(741, 751)], r.doors);
  ok("extracted_mask", d[910], r.extractedMask);
  for (let i = 0; i < r.pouches.length; i++) {
    const offset = 765 + i * 9;
    ok(`pouch[${i}].position`, [d.readInt32LE(offset), d.readInt32LE(offset + 4), d[offset + 8]],
      [r.pouches[i].x, r.pouches[i].y, Number(r.pouches[i].nonempty)]);
  }
  ok("player_count", d[227], r.playerCount);
  ok("tick", d.readUInt32LE(664), r.tick);
  for (const [index, field] of ["cx", "cy", "r", "ncx", "ncy", "nr"].entries())
    ok(`storm.${field}`, d.readInt32LE(676 + index * 4), r.storm[field]);
  ok("storm.shrinks", d[700], r.storm.shrinks);
  ok("storm.next_shrink_tick", d.readUInt32LE(701), r.storm.nextShrinkTick);
  ok("collector.state", d[705], r.collector.state);
  ok("collector.x", d.readInt32LE(706), r.collector.x);
  ok("collector.y", d.readInt32LE(710), r.collector.y);
  ok("collector.target", d[714], r.collector.target);
  ok("collector.lock_start", d.readUInt32LE(719), r.collector.lockStart);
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
  ok("player.index", p[72], pd.index);
  ok("player.hp", p[87], pd.hp);
  ok("player.armour", p[88], pd.armour);
  ok("player.last_damage_tick", p.readUInt32LE(121), pd.lastDamageTick);
  ok("player.opening", p[131], pd.opening);
  ok("player.open_start", p.readUInt32LE(132), pd.openStart);
  ok("player.extract_exit", p[136], pd.extractExit);
  ok("player.extract_start", p.readUInt32LE(137), pd.extractStart);
  ok("player.bag_nonempty", p[186], Number(pd.bagNonempty));
  const logData = (await dd.base.getAccountInfo(pdas.log(raid)))!.data;
  const log: any = dd.decode("raidLog", logData);
  ok("log.kill_count", logData[40], log.killCount);
  for (let i = 0; i < log.killCount; i++) {
    const offset = 41 + i * 9;
    const kill = log.kills[i];
    ok(`log.kills[${i}]`, [logData.readUInt32LE(offset), ...logData.subarray(offset + 4, offset + 9)],
      [kill.tick, kill.killer, kill.victim, kill.cause, kill.weapon, Number(kill.bagDropped)]);
  }
  const bag = (await dd.base.getAccountInfo(pdas.bag(raid, owner)))!.data;
  const decodedBag: any = dd.decode("bag", bag);
  for (let i = 0; i < 6; i++) {
    const offset = 72 + i * 10;
    ok(`bag.items[${i}]`, [bag[offset], bag[offset + 1], bag.readBigUInt64LE(offset + 2)],
      [decodedBag.items[i].kind, decodedBag.items[i].tier, decodedBag.items[i].value.toString()]);
  }
  const c = (await dd.base.getAccountInfo(pdas.config()))!.data;
  const cd: any = dd.decode("config", c);
  ok("config.raids_created", c.readBigUInt64LE(219), cd.raidsCreated.toString());
})();
