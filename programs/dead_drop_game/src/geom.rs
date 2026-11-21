//! Integer geometry on the Warehouse grid. Positions are centimetres; 1 tile = 100 cm.
use crate::map_data::*;

pub const TILE: i32 = 100;
pub const PLAYER_HALF: i32 = 25; // player box half-size (cm)

pub const DOOR_CLOSED: u8 = 0;
pub const DOOR_OPEN: u8 = 1;
pub const DOOR_BROKEN: u8 = 2;

pub fn isqrt(n: u64) -> u64 {
    if n < 2 { return n; }
    // Integer Newton iteration (no floats onchain).
    let mut x = n;
    let mut y = (x + 1) / 2;
    while y < x { x = y; y = (x + n / x) / 2; }
    x
}

pub fn dist2(ax: i32, ay: i32, bx: i32, by: i32) -> u64 {
    let dx = (ax - bx) as i64;
    let dy = (ay - by) as i64;
    (dx * dx + dy * dy) as u64
}
pub fn dist(ax: i32, ay: i32, bx: i32, by: i32) -> u64 { isqrt(dist2(ax, ay, bx, by)) }

pub fn tile_centre(t: (u8, u8)) -> (i32, i32) { (t.0 as i32 * TILE + TILE / 2, t.1 as i32 * TILE + TILE / 2) }

pub fn is_wall_tile(tx: i32, ty: i32) -> bool {
    if tx < 0 || ty < 0 || tx >= MAP_W || ty >= MAP_H { return true; }
    (WALLS[ty as usize] >> tx) & 1 == 1
}

pub fn door_at(tx: i32, ty: i32) -> Option<usize> {
    for (i, d) in DOORS.iter().enumerate() {
        if (d.0 as i32 == tx && d.1 as i32 == ty) || (d.2 as i32 == tx && d.3 as i32 == ty) { return Some(i); }
    }
    None
}

pub fn door_centre(i: usize) -> (i32, i32) {
    let d = DOORS[i];
    ((d.0 as i32 + d.2 as i32 + 1) * TILE / 2, (d.1 as i32 + d.3 as i32 + 1) * TILE / 2)
}

/// Tile blocks movement / sight: walls always, doors while closed.
pub fn blocked_tile(tx: i32, ty: i32, doors: &[u8; 10]) -> bool {
    if is_wall_tile(tx, ty) { return true; }
    match door_at(tx, ty) { Some(i) => doors[i] == DOOR_CLOSED, None => false }
}

pub fn blocked_point(x: i32, y: i32, doors: &[u8; 10]) -> bool {
    blocked_tile(x.div_euclid(TILE), y.div_euclid(TILE), doors)
}

/// Player box (2 * PLAYER_HALF) fits at (x, y).
pub fn box_free(x: i32, y: i32, doors: &[u8; 10]) -> bool {
    let h = PLAYER_HALF;
    !(blocked_point(x - h, y - h, doors) || blocked_point(x + h, y - h, doors)
        || blocked_point(x - h, y + h, doors) || blocked_point(x + h, y + h, doors))
}

/// Line of sight between two points, sampled every 25 cm. Walls and closed doors block.
pub fn los(ax: i32, ay: i32, bx: i32, by: i32, doors: &[u8; 10]) -> bool {
    let d = dist(ax, ay, bx, by) as i64;
    let steps = (d / 25).max(1);
    for i in 0..=steps {
        let x = ax as i64 + (bx - ax) as i64 * i / steps;
        let y = ay as i64 + (by - ay) as i64 * i / steps;
        if blocked_point(x as i32, y as i32, doors) { return false; }
    }
    true
}

/// Move a box from (x, y) by (dx, dy) with wall sliding. Sub-steps of at most 20 cm.
pub fn slide_move(x: i32, y: i32, dx: i32, dy: i32, doors: &[u8; 10]) -> (i32, i32) {
    let len = dist(0, 0, dx, dy) as i32;
    let steps = (len / 20).max(1);
    let (mut cx, mut cy) = (x, y);
    for i in 1..=steps {
        let tx = x + dx * i / steps;
        let ty = y + dy * i / steps;
        if box_free(tx, cy, doors) { cx = tx; }
        if box_free(cx, ty, doors) { cy = ty; }
    }
    (cx, cy)
}

/// Step from (x, y) toward (tx, ty) by at most `step` cm. Returns the new point.
pub fn step_toward(x: i32, y: i32, tx: i32, ty: i32, step: i32) -> (i32, i32) {
    let d = dist(x, y, tx, ty) as i32;
    if d <= step || d == 0 { return (tx, ty); }
    (x + (tx - x) * step / d, y + (ty - y) * step / d)
}

pub fn tile_waypoint(x: i32, y: i32) -> usize {
    let tx = x.div_euclid(TILE).clamp(0, MAP_W - 1);
    let ty = y.div_euclid(TILE).clamp(0, MAP_H - 1);
    let w = TILE_WP[(ty * MAP_W + tx) as usize];
    if w == 255 { 0 } else { w as usize }
}

pub fn next_hop(from: usize, to: usize) -> usize { NEXT_HOP[from * WAYPOINT_COUNT + to] as usize }

pub fn waypoint(i: usize) -> (i32, i32) { tile_centre(WAYPOINTS[i]) }

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn isqrt_exact() {
        for n in [0u64, 1, 2, 3, 4, 15, 16, 17, 99, 100, 101, 1 << 40, u32::MAX as u64] {
            let r = isqrt(n);
            assert!(r * r <= n && (r + 1) * (r + 1) > n, "{n}");
        }
    }
    #[test]
    fn walls_and_doors() {
        let closed = [DOOR_CLOSED; 10];
        let open = [DOOR_OPEN; 10];
        assert!(is_wall_tile(0, 0));
        assert!(!is_wall_tile(5, 5));
        let (dx, dy) = (DOORS[0].0 as i32, DOORS[0].1 as i32);
        assert!(blocked_tile(dx, dy, &closed));
        assert!(!blocked_tile(dx, dy, &open));
        // through the hall door when open, blocked when closed
        assert!(!los(1050, 1900, 1050, 2400, &closed));
        assert!(los(1050, 1900, 1050, 2400, &open));
    }
    #[test]
    fn slide_stops_at_wall() {
        let doors = [DOOR_CLOSED; 10];
        let (x, _y) = slide_move(200, 500, -500, 0, &doors);
        assert!(x >= 100 + PLAYER_HALF, "x={x}");
    }
    #[test]
    fn spawns_and_crates_are_free() {
        let doors = [DOOR_CLOSED; 10];
        for s in SPAWNS.iter().chain(CRATE_SPAWNS.iter()).chain(EXITS.iter()) {
            let (x, y) = tile_centre(*s);
            assert!(box_free(x, y, &doors), "{s:?}");
        }
    }
}
