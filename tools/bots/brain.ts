// Free Play bot brain + shared map helpers. Bots submit inputs through the same program as players
// (PRD F17), so they follow the same rules. Also used by the load test and the devnet raid test.
import { Connection, Keypair, PublicKey, Transaction, TransactionInstruction } from "@solana/web3.js";
import map from "../../client/Assets/DeadDrop/Data/warehouse.json";
import { DeadDrop, NONE, pdas } from "../sdk";

const T = 100;
const W = map.width;
const N = map.waypoints.length;
export const tileCentre = ([x, y]: number[]) => [x * T + 50, y * T + 50];
const isWall = (tx: number, ty: number) => tx < 0 || ty < 0 || tx >= W || ty >= W || map.rows[ty][tx] === "#";
function doorAt(tx: number, ty: number) { return map.doors.findIndex((d) => d.tiles.some(([x, y]) => x === tx && y === ty)); }
function blocked(x: number, y: number, doors: number[]) {
  const tx = Math.floor(x / T), ty = Math.floor(y / T);
  if (isWall(tx, ty)) return true;
  const d = doorAt(tx, ty);
  return d >= 0 && doors[d] === 0;
}
export function los(ax: number, ay: number, bx: number, by: number, doors: number[]) {
  const d = Math.hypot(bx - ax, by - ay), n = Math.max(1, Math.floor(d / 25));
  for (let i = 0; i <= n; i++) if (blocked(ax + ((bx - ax) * i) / n, ay + ((by - ay) * i) / n, doors)) return false;
  return true;
}
const OPEN = Array(10).fill(1);
const tileWp = (x: number, y: number) => { const w = map.tileWp[Math.floor(y / T) * W + Math.floor(x / T)]; return w === 255 ? 0 : w; };
const wp = (i: number) => tileCentre(map.waypoints[i]);
/** Same navigation as the Collector onchain: straight if visible, else next hop on the waypoint graph. */
export function nav(x: number, y: number, gx: number, gy: number, doors: number[]): number[] {
  if (los(x, y, gx, gy, doors)) return [gx, gy];
  const cw = tileWp(x, y), gw = tileWp(gx, gy);
  if (cw === gw) return [gx, gy];
  const nh = map.nextHop[cw * N + gw];
  const [nx, ny] = wp(nh);
  return los(x, y, nx, ny, OPEN) ? [nx, ny] : wp(cw);
}
export const doorCentre = (i: number) => { const [[x0, y0], [x1, y1]] = map.doors[i].tiles; return [((x0 + x1 + 1) * T) / 2, ((y0 + y1 + 1) * T) / 2]; };
export const exitPos = (raid: any, k: number) => tileCentre(map.exits[raid.exits[k]]);
export const cratePos = (raid: any, i: number) => tileCentre(map.crateSpawns[raid.crates[i].spawn]);

export interface Agent {
  owner: PublicKey;
  signer: Keypair; // session key (players) or the bot key itself (bots)
  conn: Connection;
  counter: number;
  lastFire: number;
  lastFinish?: number;
  stats: { sent: number; failed: number; actions: Record<string, number> };
}

/** Fire-and-forget send to the rollup; errors counted in the background. */
export async function blast(a: Agent, ixs: TransactionInstruction[], blockhash: string, kind: string) {
  const tx = new Transaction().add(...ixs);
  tx.feePayer = a.signer.publicKey;
  tx.recentBlockhash = blockhash;
  tx.sign(a.signer);
  a.stats.sent++;
  a.stats.actions[kind] = (a.stats.actions[kind] || 0) + 1;
  // Not awaited: the caller keeps its 10 Hz rhythm while the send is in flight.
  a.conn.sendRawTransaction(tx.serialize(), { skipPreflight: true }).then((sig) => {
    if (kind !== "input") a.conn.confirmTransaction(sig, "confirmed").then((r) => { if (r.value.err) { a.stats.failed++; a.stats.actions[kind + "_err"] = (a.stats.actions[kind + "_err"] || 0) + 1; } }).catch(() => {});
  }).catch(() => { a.stats.failed++; });
}

/** One decision step for one agent. `raid` and `players` are the latest decoded onchain states. */
/** Three bot skill levels (PRD F17): how far they notice you, how often they cast, and how well they aim. */
export const SKILLS = [
  { name: "rookie", sightCm: 700, fireGapTicks: 46, aimErrorRad: 0.32 },
  { name: "regular", sightCm: 1000, fireGapTicks: 30, aimErrorRad: 0.14 },
  { name: "veteran", sightCm: 1300, fireGapTicks: 18, aimErrorRad: 0.04 },
];

export async function step(dd: DeadDrop, raidPk: PublicKey, raid: any, players: any[], me: any, a: Agent, blockhash: string, opts: { shoot: boolean; bagNonEmpty: boolean; extractEarly?: boolean; skill?: number }) {
  if (!me || me.status !== 0 || raid.state !== 3) return;
  const t = raid.tick;
  const R = raid.rules;
  const owner = a.owner, signer = a.signer.publicKey;
  // Channels in progress.
  // A crate channel: finish once, retry briefly, then give up (crate taken, or we got hit).
  if (me.opening !== NONE && t < me.openStart + R.crateOpenTicks + 20 && !raid.crates[me.opening]?.opened) {
    if (t >= me.openStart + R.crateOpenTicks + 1 && t - (a as any).lastFinish > 4) { (a as any).lastFinish = t; await blast(a, [await dd.finishOpenIx(raidPk, owner, signer, 0)], blockhash, "finish_open"); }
    return;
  }
  if (me.extractExit !== NONE && t < me.extractStart + R.extractTicks + 20 && (me.lastDamageTick === 0 || me.lastDamageTick < me.extractStart)) {
    if (t >= me.extractStart + R.extractTicks + 1 && t - (a as any).lastFinish > 4) { (a as any).lastFinish = t; await blast(a, [await dd.extractIx(raidPk, owner, signer)], blockhash, "extract"); }
    return;
  }
  const [px, py] = [me.x, me.y];
  const exitsOpen = t >= R.exitsOpenTick;
  let goal: number[] | null = null;
  const c = raid.collector;
  const hunted = c.target === me.index && c.state !== 0 && Math.hypot(c.x - px, c.y - py) < 1500;
  if (exitsOpen && (opts.bagNonEmpty || hunted || t > R.raidEndTick - 1400 || opts.extractEarly)) {
    let best = 0, bd = 1e9;
    // Prefer exits still inside the storm (storm damage cancels extraction).
    const st = raid.storm;
    const safe = (k: number) => { const [ex, ey] = exitPos(raid, k); return st.shrinks === 0 || Math.hypot(ex - st.cx, ey - st.cy) <= st.r - 200; };
    const anySafe = [0, 1, 2].some(safe);
    for (let k = 0; k < 3; k++) { if (anySafe && !safe(k)) continue; const [ex, ey] = exitPos(raid, k); const d = Math.hypot(ex - px, ey - py); if (d < bd) { bd = d; best = k; } }
    if (bd <= R.exitRadiusCm - 20) { await blast(a, [await dd.startExtractIx(raidPk, owner, signer, best)], blockhash, "start_extract"); return; }
    goal = exitPos(raid, best);
  } else if (hunted) {
    goal = [Math.max(150, Math.min(6250, px + (px - c.x) * 4)), Math.max(150, Math.min(6250, py + (py - c.y) * 4))];
  } else {
    let bi = -1, bd = 1e9;
    for (let i = 0; i < raid.crateCount; i++) {
      if (raid.crates[i].opened) continue;
      const [cx, cy] = cratePos(raid, i);
      const d = Math.hypot(cx - px, cy - py);
      if (d < bd) { bd = d; bi = i; }
    }
    if (bi >= 0 && bd <= R.interactCm - 20) { await blast(a, [await dd.startOpenIx(raidPk, owner, signer, bi)], blockhash, "start_open"); return; }
    goal = bi >= 0 ? cratePos(raid, bi) : tileCentre(map.hotspots[me.index % 3]);
  }
  // Open a closed door that's right in front of us.
  for (let d = 0; d < 10; d++) {
    if (raid.doors[d] !== 0) continue;
    const [dx, dy] = doorCentre(d);
    if (Math.hypot(dx - px, dy - py) < 140) { await blast(a, [await dd.toggleDoorIx(raidPk, owner, signer, d)], blockhash, "toggle_door"); break; }
  }
  // Shoot the nearest visible enemy now and then (Free Play bots / test players).
  const skill = SKILLS[opts.skill ?? 1];
  if (opts.shoot && t - a.lastFire > skill.fireGapTicks) {
    let target: any = null, td = 1e9;
    for (const p of players) {
      if (!p || p.index === me.index || p.status !== 0) continue;
      const d = Math.hypot(p.x - px, p.y - py);
      if (d < skill.sightCm && d < td && los(px, py, p.x, p.y, raid.doors)) { td = d; target = p; }
    }
    if (target) {
      a.lastFire = t;
      const err = (Math.random() * 2 - 1) * skill.aimErrorRad, cos = Math.cos(err), sin = Math.sin(err);
      const ax = (target.x - px) / 4, ay = (target.y - py) / 4;
      await blast(a, [await dd.fireIx(raidPk, owner, signer, target.owner, t, Math.round(ax * cos - ay * sin), Math.round(ax * sin + ay * cos))], blockhash, "fire");
      return;
    }
  }
  const [gx, gy] = nav(px, py, goal[0], goal[1], raid.doors);
  const dx = gx - px, dy = gy - py, d = Math.max(1, Math.hypot(dx, dy));
  const stepCm = Math.min(d, 120);
  a.counter++;
  await blast(a, [await dd.inputIx(raidPk, owner, signer, {
    tick: t, counter: a.counter, mx: Math.round((dx * stepCm) / d), my: Math.round((dy * stepCm) / d), sprint: hunted || exitsOpen, aimX: Math.round(dx), aimY: Math.round(dy),
  })], blockhash, "input");
}
