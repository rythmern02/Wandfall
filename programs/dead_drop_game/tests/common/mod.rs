//! Native raid simulator for tests: drives the exact same `sim` functions the program calls.
//! Failed actions are rolled back (like a failed transaction on chain).
#![allow(dead_code)]
use anchor_lang::prelude::Pubkey;
use dead_drop_game::geom::*;
use dead_drop_game::map_data::*;
use dead_drop_game::sim::{self, POUCH_COUNT};
use dead_drop_game::state::*;
use rand::rngs::StdRng;
use rand::{Rng, SeedableRng};

pub struct World {
    pub raid: Raid,
    pub players: Vec<PlayerState>,
    pub bags: Vec<Bag>,
    pub pouches: Vec<Pouch>,
    pub secret: RaidSecret,
    pub log: RaidLog,
    pub slot: u64,
    pub counters: Vec<u64>,
    pub rng: StdRng,
}

pub fn empty_log() -> RaidLog {
    RaidLog { raid: Pubkey::default(), kill_count: 0, kills: [Kill::default(); MAX_PLAYERS], path_len: 0, path: [0; PATH_SAMPLES] }
}

/// Short raids for property tests: same rules, compressed clock.
pub fn fast_rules() -> Rules {
    let mut r = Rules::prd_defaults();
    r.storm_first_tick = 90;
    r.storm_interval_ticks = 90;
    r.collector_wake_tick = 60;
    r.exits_open_tick = 120;
    r.raid_end_tick = 420;
    r
}

impl World {
    pub fn new(n: usize, pool: u64, bots: u8, rules: Rules, seed: u64) -> Self {
        let mut rng = StdRng::seed_from_u64(seed);
        let mut raid = Raid { rules, player_count: n as u8, pool_total: pool, bot_mask: bots, state: RaidState::Locking as u8, ..Default::default() };
        let mut players = vec![];
        let mut bags = vec![];
        let mut pouches = vec![];
        for i in 0..n {
            let owner = Pubkey::new_unique();
            raid.players[i] = owner;
            players.push(PlayerState { owner, index: i as u8, is_bot: bots & (1 << i) != 0, ..Default::default() });
            bags.push(Bag { owner, ..Default::default() });
            pouches.push(Pouch { index: 0, ..Default::default() });
            pouches.push(Pouch { index: 1, ..Default::default() });
        }
        let s1: [u8; 32] = rng.gen();
        sim::on_lock_seed(&mut raid, s1);
        raid.state = RaidState::Ready as u8;
        let mut secret = RaidSecret::default();
        let s2: [u8; 32] = rng.gen();
        sim::on_loot_seed(&raid, &mut secret, s2);
        raid.loot_ready = true;
        {
            let mut refs: Vec<&mut PlayerState> = players.iter_mut().collect();
            sim::start(&mut raid, &mut refs);
        }
        World { raid, players, bags, pouches, secret, log: empty_log(), slot: 1000, counters: vec![0; n], rng }
    }

    /// No storm, no Collector: for tests that only look at one rule.
    pub fn calm(&mut self) {
        self.raid.rules.collector_enabled = false;
        self.raid.storm.next_shrink_tick = u32::MAX / 2;
    }
    /// No storm.
    pub fn no_storm(&mut self) { self.raid.storm.next_shrink_tick = u32::MAX / 2; }

    pub fn n(&self) -> usize { self.players.len() }

    pub fn tick(&mut self) -> bool {
        assert!(self.raid.state == RaidState::Live as u8, "raid ended at tick {}", self.raid.tick);
        self.slot += 5;
        let values: Vec<u64> = self.bags.iter().map(|b| b.value()).collect();
        let mut refs: Vec<&mut PlayerState> = self.players.iter_mut().collect();
        sim::tick(&mut self.raid, &mut refs, &values, Some(&mut self.log), self.slot)
    }

    pub fn input(&mut self, i: usize, mx: i16, my: i16, sprint: bool) -> anchor_lang::Result<()> {
        self.counters[i] += 1;
        let (t, c) = (self.raid.tick, self.counters[i]);
        let snap = self.players[i].clone();
        let r = sim::apply_input(&self.raid, &mut self.players[i], t, c, mx, my, sprint, mx, my);
        if r.is_err() { self.players[i] = snap; }
        r
    }

    pub fn fire_at(&mut self, i: usize, j: usize, aim_error_cm: i32) -> anchor_lang::Result<sim::FireOutcome> {
        let (sx, sy) = (self.players[i].x, self.players[i].y);
        let (tx, ty) = (self.players[j].x + aim_error_cm, self.players[j].y);
        let (ax, ay) = (((tx - sx) / 4) as i16, ((ty - sy) / 4) as i16);
        let snap = (self.players[i].clone(), self.players[j].clone());
        let t = self.raid.tick;
        let (a, b) = two(&mut self.players, i, j);
        let r = sim::fire(&self.raid, a, Some(b), t, ax, ay);
        if r.is_err() { self.players[i] = snap.0; self.players[j] = snap.1; }
        r
    }

    pub fn start_open(&mut self, i: usize, c: u8) -> anchor_lang::Result<()> {
        let snap = self.players[i].clone();
        let r = sim::start_open(&self.raid, &mut self.players[i], c);
        if r.is_err() { self.players[i] = snap; }
        r
    }

    pub fn finish_open(&mut self, i: usize, k: usize) -> anchor_lang::Result<()> {
        let idx = i * 2 + k;
        let snap = (self.raid.clone(), self.players[i].clone(), self.bags[i].clone(), self.pouches[idx].clone());
        let r = sim::finish_open(&mut self.raid, &self.secret, &mut self.players[i], &mut self.bags[i], Some((&mut self.pouches[idx], idx)));
        if r.is_err() { self.raid = snap.0; self.players[i] = snap.1; self.bags[i] = snap.2; self.pouches[idx] = snap.3; }
        r
    }

    pub fn drop_item(&mut self, i: usize, slot: usize, k: usize) -> anchor_lang::Result<()> {
        let idx = i * 2 + k;
        let snap = (self.raid.clone(), self.players[i].clone(), self.bags[i].clone(), self.pouches[idx].clone());
        let r = sim::drop_item(&mut self.raid, &mut self.players[i], &mut self.bags[i], &mut self.pouches[idx], idx, slot);
        if r.is_err() { self.raid = snap.0; self.players[i] = snap.1; self.bags[i] = snap.2; self.pouches[idx] = snap.3; }
        r
    }

    pub fn pickup_pouch(&mut self, i: usize, idx: usize) -> anchor_lang::Result<usize> {
        let snap = (self.raid.clone(), self.players[i].clone(), self.bags[i].clone(), self.pouches[idx].clone());
        let r = sim::pickup_pouch(&mut self.raid, &mut self.players[i], &mut self.bags[i], &mut self.pouches[idx], idx);
        if r.is_err() { self.raid = snap.0; self.players[i] = snap.1; self.bags[i] = snap.2; self.pouches[idx] = snap.3; }
        r
    }

    pub fn pickup_body(&mut self, i: usize, j: usize) -> anchor_lang::Result<usize> {
        let snap = (self.players[i].clone(), self.players[j].clone(), self.bags[i].clone(), self.bags[j].clone());
        let (a, b) = two(&mut self.players, i, j);
        let (ba, bb) = two(&mut self.bags, i, j);
        let r = sim::pickup_body(&self.raid, a, ba, b, bb);
        if r.is_err() { self.players[i] = snap.0; self.players[j] = snap.1; self.bags[i] = snap.2; self.bags[j] = snap.3; }
        r
    }

    pub fn use_item(&mut self, i: usize, slot: usize) -> anchor_lang::Result<()> {
        let snap = (self.raid.clone(), self.players[i].clone(), self.bags[i].clone());
        let r = sim::use_item(&mut self.raid, &mut self.players[i], &mut self.bags[i], slot);
        if r.is_err() { self.raid = snap.0; self.players[i] = snap.1; self.bags[i] = snap.2; }
        r
    }

    pub fn extract(&mut self, i: usize) -> anchor_lang::Result<()> {
        let snap = self.players[i].clone();
        let r = sim::finish_extract(&self.raid, &mut self.players[i]);
        if r.is_err() { self.players[i] = snap; }
        r
    }

    /// Every loot item currently in the world (unopened crates + bags + pouches), by value.
    pub fn loot_multiset(&self) -> Vec<u64> {
        let mut v = vec![];
        for c in 0..self.raid.crate_count as usize {
            if !self.raid.crates[c].opened { v.push(self.raid.loot_values[self.secret.crate_item[c] as usize]); }
        }
        for b in &self.bags { for it in b.items.iter() { if it.kind == ItemKind::Loot as u8 { v.push(it.value); } } }
        for p in &self.pouches { for it in p.items.iter() { if it.kind == ItemKind::Loot as u8 { v.push(it.value); } } }
        v.sort_unstable();
        v
    }

    pub fn pool_multiset(&self) -> Vec<u64> {
        let mut v = self.raid.loot_values[..self.raid.crate_count as usize].to_vec();
        v.sort_unstable();
        v
    }

    /// A simple bot brain: loot, fight, run for exits; random noise on top. Returns actions taken.
    pub fn random_step(&mut self) {
        let n = self.n();
        for i in 0..n {
            if self.players[i].status != Status::Alive as u8 { continue; }
            let roll: u32 = self.rng.gen_range(0..100);
            let (px, py) = (self.players[i].x, self.players[i].y);
            // Finish anything in progress first.
            if self.players[i].opening != NONE { let k = self.rng.gen_range(0..2); let _ = self.finish_open(i, k); }
            if self.players[i].extract_exit != NONE {
                if self.extract(i).is_err() && self.players[i].last_damage_tick >= self.players[i].extract_start {
                    let k = self.players[i].extract_exit; let _ = sim::start_extract(&self.raid, &mut self.players[i], k); // hit: start again
                }
                continue;
            }
            // Hunted: sprint away from the Collector, toward an exit if open, flashbang if close.
            let c = self.raid.collector;
            if c.target as usize == i && c.state != CState::Asleep as u8 {
                let dc = dist(px, py, c.x, c.y);
                if dc < 600 {
                    if let Some(s) = self.bags[i].items.iter().position(|it| it.kind == ItemKind::Flashbang as u8) { let _ = self.use_item(i, s); }
                }
                if dc < 1500 {
                    let (fx, fy) = if sim::exits_open(&self.raid) { sim::exit_pos(&self.raid, i % EXIT_COUNT) } else { (px + (px - c.x) * 4, py + (py - c.y) * 4) };
                    let (gx, gy) = nav(px, py, fx.clamp(150, 6250), fy.clamp(150, 6250), &self.raid.doors);
                    let (dx, dy) = (gx - px, gy - py);
                    let d = dist(0, 0, dx, dy).max(1) as i32;
                    let _ = self.input(i, (dx * 40 / d) as i16, (dy * 40 / d) as i16, true);
                    if sim::exits_open(&self.raid) {
                        let k = i % EXIT_COUNT;
                        let (ex, ey) = sim::exit_pos(&self.raid, k);
                        if dist(self.players[i].x, self.players[i].y, ex, ey) <= self.raid.rules.exit_radius_cm as u64 { let _ = sim::start_extract(&self.raid, &mut self.players[i], k as u8); }
                    }
                    continue;
                }
            }
            // Goal: exit if carrying and exits open, else nearest unopened crate, else wander.
            let carrying = self.bags[i].value() > 0;
            let mut goal: Option<(i32, i32)> = None;
            if sim::exits_open(&self.raid) && (carrying || i % 2 == 0) {
                let k = (i + self.raid.tick as usize / 200) % EXIT_COUNT;
                let (ex, ey) = sim::exit_pos(&self.raid, k);
                if dist(px, py, ex, ey) <= self.raid.rules.exit_radius_cm as u64 { let _ = sim::start_extract(&self.raid, &mut self.players[i], k as u8); continue; }
                goal = Some((ex, ey));
            }
            if goal.is_none() {
                let mut best: Option<(u64, usize)> = None;
                for c in 0..self.raid.crate_count as usize {
                    if self.raid.crates[c].opened { continue; }
                    let (cx, cy) = sim::crate_pos(&self.raid, c);
                    let d = dist(px, py, cx, cy);
                    if best.map_or(true, |(bd, _)| d < bd) { best = Some((d, c)); }
                }
                if let Some((d, c)) = best {
                    if d <= self.raid.rules.interact_cm as u64 && self.players[i].opening == NONE { let _ = self.start_open(i, c as u8); continue; }
                    goal = Some(sim::crate_pos(&self.raid, c));
                }
            }
            match roll {
                0..=1 => {
                    let j = self.rng.gen_range(0..n);
                    if j != i { let err = self.rng.gen_range(-150..150); let _ = self.fire_at(i, j, err); }
                }
                10..=11 => { let s = self.rng.gen_range(0..BAG_SLOTS); let k = self.rng.gen_range(0..2); let _ = self.drop_item(i, s, k); }
                12..=14 => { let idx = self.rng.gen_range(0..POUCH_COUNT.min(2 * n)); let _ = self.pickup_pouch(i, idx); }
                15..=16 => { let j = self.rng.gen_range(0..n); if j != i { let _ = self.pickup_body(i, j); } }
                17 => { let s = self.rng.gen_range(0..BAG_SLOTS); let _ = self.use_item(i, s); }
                18 => { let d = self.rng.gen_range(0..DOOR_COUNT); let c = self.raid.collector; let _ = sim::toggle_door(&mut self.raid, &self.players[i], &[(c.x, c.y)], d); }
                19 => { let _ = sim::reload(&self.raid, &mut self.players[i]); }
                _ => {
                    let (gx, gy) = goal.unwrap_or_else(|| tile_centre(WAYPOINTS[(i * 7 + self.raid.tick as usize / 60) % WAYPOINT_COUNT]));
                    let (gx, gy) = nav(px, py, gx, gy, &self.raid.doors);
                    for d in 0..DOOR_COUNT {
                        if self.raid.doors[d] == DOOR_CLOSED && dist(px, py, door_centre(d).0, door_centre(d).1) <= 140 {
                            let c = self.raid.collector; let _ = sim::toggle_door(&mut self.raid, &self.players[i], &[(c.x, c.y)], d);
                        }
                    }
                    let jitter = self.rng.gen_range(-30..30);
                    let (dx, dy) = (gx - px + jitter, gy - py - jitter);
                    let d = dist(0, 0, dx, dy).max(1) as i32;
                    let step = 40; // ~ two ticks of sprinting
                    let _ = self.input(i, (dx * step / d) as i16, (dy * step / d) as i16, roll % 3 == 0);
                }
            }
        }
    }

    pub fn run_to_end(&mut self, check: bool) {
        let pool = self.pool_multiset();
        while self.raid.state == RaidState::Live as u8 {
            self.random_step();
            self.tick();
            if check { assert_eq!(self.loot_multiset(), pool, "loot created or destroyed at tick {}", self.raid.tick); }
        }
    }
}

/// Same navigation the Collector uses: straight if visible, else next waypoint on the graph.
pub fn nav(x: i32, y: i32, gx: i32, gy: i32, doors: &[u8; 10]) -> (i32, i32) {
    if los(x, y, gx, gy, doors) { return (gx, gy); }
    let cw = tile_waypoint(x, y);
    let gw = tile_waypoint(gx, gy);
    if cw == gw { return (gx, gy); }
    let (nx, ny) = waypoint(next_hop(cw, gw));
    if los(x, y, nx, ny, &[DOOR_OPEN; 10]) { (nx, ny) } else { waypoint(cw) }
}

pub fn two<T>(v: &mut [T], i: usize, j: usize) -> (&mut T, &mut T) {
    assert!(i != j);
    if i < j { let (a, b) = v.split_at_mut(j); (&mut a[i], &mut b[0]) } else { let (a, b) = v.split_at_mut(i); (&mut b[0], &mut a[j]) }
}
