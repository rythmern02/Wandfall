// Warehouse map generator. Single source of truth for the map.
// Writes:
//   programs/dead_drop_game/src/map_data.rs   (onchain constants)
//   client/Assets/DeadDrop/Data/warehouse.json (Unity)
//   docs/map.txt                               (human-readable)
// Coordinates: x = column (0..63, east), y = row (0..63, SOUTH = +y). 1 tile = 1 m = 100 cm.
// Run: cd tools && npx tsx mapgen/gen.ts
import fs from "fs";
import path from "path";

const W = 64, H = 64;
const ROOT = path.join(__dirname, "..", "..");
type P = [number, number];

const g: string[][] = Array.from({ length: H }, () => Array(W).fill("."));
const set = (x: number, y: number, c: string) => { g[y][x] = c; };
const rect = (x0: number, y0: number, x1: number, y1: number, c: string) => { for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) set(x, y, c); };

// Outer walls
rect(0, 0, W - 1, 0, "#"); rect(0, H - 1, W - 1, H - 1, "#"); rect(0, 0, 0, H - 1, "#"); rect(W - 1, 0, W - 1, H - 1, "#");
// Rooms: 3 north (rows 1-20), 3 south (rows 43-62), central hall rows 22-41.
rect(0, 21, W - 1, 21, "#"); rect(0, 42, W - 1, 42, "#");
rect(21, 0, 21, 21, "#"); rect(42, 0, 42, 21, "#");
rect(21, 42, 21, 63, "#"); rect(42, 42, 42, 63, "#");

// 10 doors (2 tiles each). Order defines door index 0..9.
const doors: { tiles: P[]; horizontal: boolean }[] = [];
const door = (tiles: P[], horizontal: boolean) => { doors.push({ tiles, horizontal }); for (const [x, y] of tiles) set(x, y, "D"); };
door([[10, 21], [11, 21]], true);  // 0 NW room -> hall
door([[31, 21], [32, 21]], true);  // 1 N room  -> hall
door([[52, 21], [53, 21]], true);  // 2 NE room -> hall
door([[10, 42], [11, 42]], true);  // 3 SW room -> hall
door([[31, 42], [32, 42]], true);  // 4 S room  -> hall
door([[52, 42], [53, 42]], true);  // 5 SE room -> hall
door([[21, 10], [21, 11]], false); // 6 NW <-> N
door([[42, 10], [42, 11]], false); // 7 N  <-> NE
door([[21, 52], [21, 53]], false); // 8 SW <-> S
door([[42, 52], [42, 53]], false); // 9 S  <-> SE
// Always-open gaps (corner rooms get a second way out).
for (const [x0, y] of [[16, 21], [45, 21], [16, 42], [45, 42]] as P[]) rect(x0, y, x0 + 2, y, ".");

// Cover inside rooms (partial walls) and hall pillars.
rect(4, 8, 12, 8, "#"); rect(26, 14, 37, 14, "#"); rect(50, 6, 50, 14, "#");
rect(4, 55, 12, 55, "#"); rect(26, 49, 37, 49, "#"); rect(50, 49, 50, 57, "#");
for (const [x, y] of [[8, 26], [8, 36], [24, 29], [24, 34], [39, 29], [39, 34], [55, 26], [55, 36]] as P[]) rect(x, y, x + 1, y + 1, "#");
rect(30, 26, 33, 26, "#"); rect(30, 37, 33, 37, "#");

// Points of interest
const hotspots: P[] = [[16, 31], [32, 31], [48, 31]];
const crateSpawns: P[] = [
  // around hotspots (12)
  [14, 29], [18, 29], [14, 34], [18, 34], [30, 29], [34, 29], [30, 34], [34, 34], [46, 29], [50, 29], [46, 34], [50, 34],
  // rooms (18): 3 per room
  [5, 4], [16, 12], [8, 17], [25, 5], [38, 9], [32, 18], [46, 4], [58, 12], [55, 18],
  [5, 46], [16, 50], [8, 59], [25, 58], [38, 54], [32, 46], [46, 59], [58, 50], [55, 46],
];
const exits: P[] = [[3, 3], [60, 3], [3, 60], [60, 60], [2, 31], [61, 31]];
const spawns: P[] = [
  [2, 12], [12, 2], [31, 2], [40, 2], [52, 2], [61, 12],
  [2, 51], [12, 61], [31, 61], [40, 61], [52, 61], [61, 51],
  [2, 25], [2, 38], [61, 25], [61, 38],
];
// Collector navigation waypoints: room centres, both sides of each door/gap, hall nodes.
const waypoints: P[] = [
  [10, 11], [31, 7], [53, 11], [10, 52], [31, 56], [53, 52], // room centres 0-5
  [32, 31], [16, 31], [48, 31], [5, 31], [58, 31], [24, 24], [40, 24], [24, 39], [40, 39], // hall 6-14
];
for (const d of doors) {
  const [x, y] = d.tiles[0];
  if (d.horizontal) { waypoints.push([x, y - 2], [x, y + 2]); } else { waypoints.push([x - 2, y], [x + 2, y]); }
}
for (const [x0, y] of [[17, 21], [46, 21], [17, 42], [46, 42]] as P[]) waypoints.push([x0, y - 2], [x0, y + 2]);

for (const [x, y] of crateSpawns) { if (g[y][x] !== ".") throw new Error(`crate spawn on wall ${x},${y}`); set(x, y, "c"); }
for (const [x, y] of exits) { if (g[y][x] !== ".") throw new Error(`exit on wall ${x},${y}`); set(x, y, "E"); }
for (const [x, y] of spawns) { if (g[y][x] !== ".") throw new Error(`spawn on wall ${x},${y}`); set(x, y, "S"); }
for (const [x, y] of hotspots) if (g[y][x] === ".") set(x, y, "H");
for (const [x, y] of waypoints) { if (g[y][x] === "#" || g[y][x] === "D") throw new Error(`waypoint on wall ${x},${y}`); }

// ---------- derived navigation data ----------
const wall = (x: number, y: number) => x < 0 || y < 0 || x >= W || y >= H || g[y][x] === "#";
// LOS between tile centres, sampled every 0.1 tile with +-0.3 tile clearance. Doors count as passable.
function los(a: P, b: P): boolean {
  const ax = a[0] + 0.5, ay = a[1] + 0.5, bx = b[0] + 0.5, by = b[1] + 0.5;
  const d = Math.hypot(bx - ax, by - ay), n = Math.max(1, Math.ceil(d / 0.1));
  const nx = d ? -(by - ay) / d : 0, ny = d ? (bx - ax) / d : 0;
  for (let i = 0; i <= n; i++) {
    const t = i / n, px = ax + (bx - ax) * t, py = ay + (by - ay) * t;
    for (const o of [-0.3, 0, 0.3]) if (wall(Math.floor(px + nx * o), Math.floor(py + ny * o))) return false;
  }
  return true;
}
// Greedy fill: every walkable tile must see at least one waypoint. For a tile that sees none,
// add a waypoint there and bridge it to the existing graph along the BFS grid path
// (string-pulled: a new waypoint wherever line of sight to the previous one breaks).
const passable = (x: number, y: number) => !wall(x, y);
function bridge(from: P) {
  const key = (x: number, y: number) => y * W + x;
  const prev = new Map<number, number>();
  const q: P[] = [from];
  prev.set(key(...from), -1);
  const isWp = (x: number, y: number) => waypoints.some((w) => w[0] === x && w[1] === y && !(x === from[0] && y === from[1]));
  let end: P | null = null;
  while (q.length) {
    const [x, y] = q.shift()!;
    if (isWp(x, y)) { end = [x, y]; break; }
    for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
      const nx = x + dx, ny = y + dy;
      if (passable(nx, ny) && !prev.has(key(nx, ny))) { prev.set(key(nx, ny), key(x, y)); q.push([nx, ny]); }
    }
  }
  if (!end) throw new Error("unreachable tile");
  const path: P[] = [];
  for (let k = key(...end); k !== -1; k = prev.get(k)!) path.push([k % W, Math.floor(k / W)]);
  path.reverse(); // from -> end
  let cur = path[0];
  for (let j = 1; j < path.length; j++) {
    if (!los(cur, path[j])) { const p = path[j - 1]; waypoints.push(p); cur = p; }
  }
}
for (let y = 1; y < H - 1; y++) for (let x = 1; x < W - 1; x++) {
  if (wall(x, y)) continue;
  if (!waypoints.some((w) => los([x, y], w))) { waypoints.push([x, y]); bridge([x, y]); }
}
const N = waypoints.length;
if (N > 64) throw new Error(`too many waypoints: ${N}`);
const INF = 1e9;
const dist = Array.from({ length: N }, () => Array(N).fill(INF));
const next = Array.from({ length: N }, () => Array(N).fill(255));
for (let i = 0; i < N; i++) { dist[i][i] = 0; next[i][i] = i; }
for (let i = 0; i < N; i++) for (let j = 0; j < N; j++) if (i !== j && los(waypoints[i], waypoints[j])) {
  dist[i][j] = Math.hypot(waypoints[i][0] - waypoints[j][0], waypoints[i][1] - waypoints[j][1]); next[i][j] = j;
}
for (let k = 0; k < N; k++) for (let i = 0; i < N; i++) for (let j = 0; j < N; j++)
  if (dist[i][k] + dist[k][j] < dist[i][j]) { dist[i][j] = dist[i][k] + dist[k][j]; next[i][j] = next[i][k]; }
for (let i = 0; i < N; i++) for (let j = 0; j < N; j++) if (next[i][j] === 255) throw new Error(`waypoint graph disconnected ${i}->${j}`);
// Every walkable tile -> nearest waypoint with LOS (else nearest by distance).
const tileWp: number[] = [];
for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
  if (wall(x, y)) { tileWp.push(255); continue; }
  let best = -1, bd = INF, fb = -1, fd = INF;
  for (let i = 0; i < N; i++) {
    const d = Math.hypot(waypoints[i][0] - x, waypoints[i][1] - y);
    if (d < fd) { fd = d; fb = i; }
    if (d < bd && los([x, y], waypoints[i])) { bd = d; best = i; }
  }
  tileWp.push(best >= 0 ? best : fb);
}

// ---------- outputs ----------
const txt = g.map((r) => r.join("")).join("\n");
fs.writeFileSync(path.join(ROOT, "docs", "map.txt"),
  `Warehouse 64x64 (1 char = 1 m). # wall, D door, c crate spawn, E exit candidate, S player spawn, H loot hotspot.\n\n${txt}\n`);

const wallRows = g.map((r) => { let v = 0n; r.forEach((c, x) => { if (c === "#") v |= 1n << BigInt(x); }); return v; });
const pts = (a: P[]) => a.map(([x, y]) => `(${x}, ${y})`).join(", ");
const rs = `// @generated by tools/mapgen/gen.ts. Do not edit by hand.
// Warehouse map. x = column, y = row (south = +y). 1 tile = 100 cm.
pub const MAP_W: i32 = ${W};
pub const MAP_H: i32 = ${H};
/// Bit x of WALLS[y] set = wall tile.
pub const WALLS: [u64; ${H}] = [${wallRows.map((v) => "0x" + v.toString(16)).join(", ")}];
pub const DOOR_COUNT: usize = ${doors.length};
/// Each door is 2 tiles: (x0, y0, x1, y1).
pub const DOORS: [(u8, u8, u8, u8); ${doors.length}] = [${doors.map((d) => `(${d.tiles[0][0]}, ${d.tiles[0][1]}, ${d.tiles[1][0]}, ${d.tiles[1][1]})`).join(", ")}];
pub const HOTSPOTS: [(u8, u8); ${hotspots.length}] = [${pts(hotspots)}];
pub const CRATE_SPAWNS: [(u8, u8); ${crateSpawns.length}] = [${pts(crateSpawns)}];
pub const EXITS: [(u8, u8); ${exits.length}] = [${pts(exits)}];
pub const SPAWNS: [(u8, u8); ${spawns.length}] = [${pts(spawns)}];
pub const WAYPOINT_COUNT: usize = ${N};
pub const WAYPOINTS: [(u8, u8); ${N}] = [${pts(waypoints)}];
/// NEXT_HOP[from * WAYPOINT_COUNT + to] = next waypoint on the shortest path.
pub const NEXT_HOP: [u8; ${N * N}] = [${next.flat().join(",")}];
/// TILE_WP[y * 64 + x] = nearest visible waypoint (255 for walls).
pub const TILE_WP: [u8; ${W * H}] = [${tileWp.join(",")}];
`;
fs.writeFileSync(path.join(ROOT, "programs", "dead_drop_game", "src", "map_data.rs"), rs);

const json = {
  name: "Warehouse", width: W, height: H, tileCm: 100, yAxis: "south-positive (row index)",
  rows: g.map((r) => r.join("")),
  doors: doors.map((d, i) => ({ index: i, tiles: d.tiles, horizontal: d.horizontal })),
  hotspots, crateSpawns, exits, spawns, waypoints,
  nextHop: next.flat(), tileWp,
};
fs.mkdirSync(path.join(ROOT, "client", "Assets", "DeadDrop", "Data"), { recursive: true });
fs.writeFileSync(path.join(ROOT, "client", "Assets", "DeadDrop", "Data", "warehouse.json"), JSON.stringify(json, null, 1));
console.log(txt);
console.log(`doors=${doors.length} crates=${crateSpawns.length} exits=${exits.length} spawns=${spawns.length} waypoints=${N}`);
