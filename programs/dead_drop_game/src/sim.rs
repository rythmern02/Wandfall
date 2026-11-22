//! All game rules as pure functions over account structs. The program's instructions are thin
//! wrappers around these, and the property tests drive them directly (no runtime needed).
//!
//! Privacy rule: functions that see bag values (tick's Collector targeting, crate rolls) only ever
//! write *which player* to public state, never amounts.
use crate::errors::GameError;
use crate::geom::*;
use crate::map_data::*;
use crate::state::*;
use anchor_lang::prelude::*;
use solana_sha256_hasher::hashv;

pub const POUCH_COUNT: usize = 2 * MAX_PLAYERS;
pub const W_PISTOL: u8 = 0;
pub const W_SHOTGUN: u8 = 1;
pub const W_RIFLE: u8 = 2;
pub const EXTRA_WEAPON_BASE: u8 = 10;

pub fn rand(seed: &[u8; 32], tag: &[u8], i: u32) -> u64 {
    let h = hashv(&[seed, tag, &i.to_le_bytes()]);
    u64::from_le_bytes(h.to_bytes()[..8].try_into().unwrap())
}

/// k distinct values from 0..n (partial Fisher-Yates), deterministic in the seed.
pub fn pick_distinct(seed: &[u8; 32], tag: &[u8], k: usize, n: usize) -> Vec<u8> {
    let mut v: Vec<u8> = (0..n as u8).collect();
    for i in 0..k.min(n) {
        let j = i + (rand(seed, tag, i as u32) % (n - i) as u64) as usize;
        v.swap(i, j);
    }
    v.truncate(k.min(n));
    v
}

fn bit(i: usize) -> u8 { 1u8 << i }
pub fn per_tick(cm_s: u16, tick_ms: u16) -> i32 { (cm_s as i32 * tick_ms as i32) / 1000 }

// ------------------------------------------------------------------ lock (public VRF)

/// Called from the base-layer VRF callback. Places everything public and fixes the loot item list
/// so the item values add up exactly to the pool (no loot is created or lost by rounding).
pub fn on_lock_seed(raid: &mut Raid, seed: [u8; 32]) {
    let r = raid.rules;
    let n = raid.player_count as usize;
    raid.seed = seed;
    raid.seed_ready = true;
    let crates = ((n as u32 * r.crates_per_player_pct as u32 + 99) / 100).min(MAX_CRATES as u32).max(1) as usize;
    raid.crate_count = crates as u8;

    // Tiers per item from the public tier table.
    let mut weights = [0u64; MAX_CRATES];
    for i in 0..crates {
        let roll = (rand(&seed, b"tier", i as u32) % 10_000) as u16;
        let mut acc = 0u16;
        let mut tier = 4u8;
        for (t, share) in r.tier_share_bps.iter().enumerate() {
            acc = acc.saturating_add(*share);
            if roll < acc { tier = t as u8; break; }
        }
        raid.loot_tiers[i] = tier;
        weights[i] = r.tier_mult_x10[tier as usize] as u64;
    }
    if raid.pool_total == 0 {
        raid.points_mode = true;
        for i in 0..crates { raid.loot_values[i] = weights[i] * r.points_per_mult; }
        raid.pool_total = raid.loot_values[..crates].iter().sum();
    } else {
        let wsum: u64 = weights[..crates].iter().sum();
        let mut given = 0u64;
        let mut top = 0usize;
        for i in 0..crates {
            raid.loot_values[i] = (raid.pool_total as u128 * weights[i] as u128 / wsum as u128) as u64;
            given += raid.loot_values[i];
            if weights[i] > weights[top] { top = i; }
        }
        raid.loot_values[top] += raid.pool_total - given;
    }

    let spots = pick_distinct(&seed, b"crate", crates, CRATE_SPAWNS.len());
    for i in 0..crates { raid.crates[i] = CrateSlot { spawn: spots[i], opened: false, opened_by: NONE }; }
    let ex = pick_distinct(&seed, b"exit", EXIT_COUNT, EXITS.len());
    raid.exits.copy_from_slice(&ex);
    let sp = pick_distinct(&seed, b"spawn", n, SPAWNS.len());
    for i in 0..MAX_PLAYERS { raid.spawn_of[i] = if i < n { sp[i] } else { NONE }; }

    // Storm starts covering the whole map (exits are already picked above).
    raid.storm = Storm { cx: 3200, cy: 3200, r: 4526, ..Default::default() };
    raid.storm.next_shrink_tick = r.storm_first_tick as u32;
    plan_next_storm(raid);
    let (hx, hy) = tile_centre(HOTSPOTS[1]);
    raid.collector = Collector { state: CState::Asleep as u8, x: hx, y: hy, target: NONE, door: NONE, ..Default::default() };
    raid.doors = [DOOR_CLOSED; 10];
}

/// Next storm circle: radius -25%, centre moved toward one of the raid's three exits (picked by
/// the public VRF seed), kept inside the old circle. So "the extraction points sit inside the
/// storm's path" (whitepaper): the late game converges on an exit, and leaving late is a gamble.
pub fn plan_next_storm(raid: &mut Raid) {
    let s = raid.storm;
    let nr = s.r * (100 - raid.rules.storm_shrink_pct as i32) / 100;
    let k = s.shrinks as u32;
    let e = (rand(&raid.seed, b"stormexit", k) % EXIT_COUNT as u64) as usize;
    let (ex, ey) = tile_centre(EXITS[raid.exits[e] as usize]);
    let jx = (rand(&raid.seed, b"stormx", k) % 400) as i32 - 200;
    let jy = (rand(&raid.seed, b"stormy", k) % 400) as i32 - 200;
    let (px, py) = (ex + jx, ey + jy);
    let max_off = (s.r - nr).max(0);
    let d = dist(s.cx, s.cy, px, py) as i32;
    let (ncx, ncy) = if d <= max_off { (px, py) } else { (s.cx + (px - s.cx) * max_off / d.max(1), s.cy + (py - s.cy) * max_off / d.max(1)) };
    raid.storm.ncx = ncx;
    raid.storm.ncy = ncy;
    raid.storm.nr = nr;
}

// ------------------------------------------------------------------ private VRF (inside TEE)

/// Which item goes in which crate, and the extra utility items. Written only to RaidSecret.
pub fn on_loot_seed(raid: &Raid, secret: &mut RaidSecret, seed: [u8; 32]) {
    let n = raid.crate_count as usize;
    secret.seed = seed;
    let perm = pick_distinct(&seed, b"perm", n, n);
    for i in 0..n {
        secret.crate_item[i] = perm[i];
        let roll = (rand(&seed, b"extra", i as u32) % 100) as u8;
        let mut acc = 0u8;
        let mut extra = 0u8;
        for (k, pct) in raid.rules.extra_chance_pct.iter().enumerate() {
            acc = acc.saturating_add(*pct);
            if roll < acc {
                extra = match k { 0 => ItemKind::Flashbang as u8, 1 => ItemKind::Armour as u8, 2 => ItemKind::Medkit as u8, 3 => EXTRA_WEAPON_BASE + W_SHOTGUN, _ => EXTRA_WEAPON_BASE + W_RIFLE };
                break;
            }
        }
        secret.crate_extra[i] = extra;
    }
    secret.ready = true;
}

// ------------------------------------------------------------------ start

pub fn start(raid: &mut Raid, players: &mut [&mut PlayerState]) {
    let r = raid.rules;
    for p in players.iter_mut() {
        let (x, y) = tile_centre(SPAWNS[raid.spawn_of[p.index as usize] as usize]);
        p.status = Status::Alive as u8;
        p.x = x; p.y = y;
        p.hp = r.health; p.armour = 0;
        p.weapons = [W_PISTOL, NONE];
        p.active = 0;
        p.ammo = [r.weapons[0].magazine, 0];
        p.opening = NONE; p.extract_exit = NONE; p.last_hit_by = NONE;
        p.last_damage_tick = 0; p.move_bank = 0; p.last_input_tick = 0;
        p.hist = [PosSample { tick: 0, x, y }; HIST];
    }
    raid.alive_mask = players.iter().fold(0u8, |m, p| m | bit(p.index as usize));
    raid.tick = 0;
    raid.state = RaidState::Live as u8;
}

fn live(raid: &Raid) -> Result<()> { require!(raid.state == RaidState::Live as u8, GameError::BadState); Ok(()) }
fn alive(p: &PlayerState) -> Result<()> { require!(p.status == Status::Alive as u8, GameError::NotAlive); Ok(()) }

fn finish_reload(raid: &Raid, p: &mut PlayerState) {
    if p.reloading && raid.tick >= p.reload_until {
        p.reloading = false;
        let w = p.weapons[p.active as usize];
        if w != NONE { p.ammo[p.active as usize] = raid.rules.weapons[w as usize].magazine; }
    }
}

fn record_pos(p: &mut PlayerState, tick: u32) {
    let h = (p.hist_head as usize + 1) % HIST;
    p.hist[h] = PosSample { tick, x: p.x, y: p.y };
    p.hist_head = h as u8;
}

/// Position of a player at `tick`, from the history ring (closest sample at or before `tick`).
pub fn pos_at(p: &PlayerState, tick: u32) -> (i32, i32) {
    let mut best: Option<PosSample> = None;
    for s in p.hist.iter() {
        if s.tick <= tick && best.map_or(true, |b| s.tick > b.tick) { best = Some(*s); }
    }
    best.map(|s| (s.x, s.y)).unwrap_or((p.x, p.y))
}

// ------------------------------------------------------------------ input (movement + aim)

/// One input frame. Movement is a request; the program enforces speed via a per-player bank of
/// elapsed raid ticks, and walls via sliding collision. Replays are rejected by counter and tick.
pub fn apply_input(raid: &Raid, p: &mut PlayerState, tick: u32, counter: u64, mx: i16, my: i16, sprint: bool, aim_x: i16, aim_y: i16) -> Result<()> {
    live(raid)?;
    alive(p)?;
    let r = raid.rules;
    require!(counter > p.last_counter, GameError::Replay);
    require!(tick + r.max_input_lag_ticks as u32 >= raid.tick && tick <= raid.tick + r.max_input_lead_ticks as u32, GameError::StaleTick);
    p.last_counter = counter;
    finish_reload(raid, p);
    let elapsed = raid.tick.saturating_sub(p.last_input_tick).min(255) as u8;
    p.move_bank = p.move_bank.saturating_add(elapsed).min(r.move_bank_ticks);
    p.last_input_tick = raid.tick;
    let healing = p.heal_left > 0 && raid.tick < p.heal_until;
    let sprinting = sprint && !healing;
    let speed = per_tick(if sprinting { r.sprint_cm_s } else { r.walk_cm_s }, r.tick_ms);
    let want = dist(0, 0, mx as i32, my as i32) as i32;
    if want > 0 && p.move_bank > 0 {
        let allowed = speed * p.move_bank as i32;
        let (dx, dy) = if want > allowed { (mx as i32 * allowed / want, my as i32 * allowed / want) } else { (mx as i32, my as i32) };
        let moved = dist(0, 0, dx, dy) as i32;
        let spent = ((moved + speed - 1) / speed.max(1)).min(p.move_bank as i32) as u8;
        p.move_bank -= spent;
        let (nx, ny) = slide_move(p.x, p.y, dx, dy, &raid.doors);
        p.x = nx; p.y = ny;
        if sprinting && moved > 0 { p.last_noise_tick = raid.tick; }
    }
    p.sprinting = sprinting && want > 0;
    if aim_x != 0 || aim_y != 0 { p.aim_x = aim_x; p.aim_y = aim_y; }
    record_pos(p, raid.tick);
    Ok(())
}

pub fn reload(raid: &Raid, p: &mut PlayerState) -> Result<()> {
    live(raid)?; alive(p)?;
    let w = p.weapons[p.active as usize];
    require!(w != NONE && !p.reloading, GameError::WeaponBusy);
    p.reloading = true;
    p.reload_until = raid.tick + raid.rules.weapons[w as usize].reload_ticks as u32;
    Ok(())
}

pub fn swap(raid: &Raid, p: &mut PlayerState) -> Result<()> {
    live(raid)?; alive(p)?;
    let other = 1 - p.active;
    if p.weapons[other as usize] != NONE { p.active = other; p.reloading = false; }
    Ok(())
}

// ------------------------------------------------------------------ damage & death

/// Applies damage (armour first). Returns true if this killed the player.
pub fn damage(p: &mut PlayerState, amount: u32, cause: Cause, by: u8, tick: u32) -> bool {
    if p.status != Status::Alive as u8 || amount == 0 { return false; }
    let mut left = amount;
    let a = (p.armour as u32).min(left);
    p.armour -= a as u8;
    left -= a;
    p.hp = (p.hp as u32).saturating_sub(left) as u8;
    p.last_damage_tick = tick;
    p.last_hit_by = by;
    if p.hp == 0 { kill(p, cause, tick); return true; }
    false
}

/// Death: the whole bag stays where you fell (the Bag account *is* the pouch now).
pub fn kill(p: &mut PlayerState, cause: Cause, tick: u32) {
    p.status = Status::Dead as u8;
    p.hp = 0;
    p.death_tick = tick;
    p.death_cause = cause as u8;
    p.opening = NONE;
    p.extract_exit = NONE;
}

pub fn log_kill(log: &mut RaidLog, k: Kill) {
    if (log.kill_count as usize) < MAX_PLAYERS { log.kills[log.kill_count as usize] = k; log.kill_count += 1; }
}

// ------------------------------------------------------------------ combat

#[derive(Debug, Clone, Copy, PartialEq, Default)]
pub struct FireOutcome { pub hit: bool, pub damage: u32, pub killed: bool }

/// Hitscan. The shooter names a target (from client aim assist); the program checks the shot
/// against the target's position at `fire_tick` with a latency tolerance, range and line of sight.
pub fn fire(raid: &Raid, s: &mut PlayerState, target: Option<&mut PlayerState>, fire_tick: u32, aim_x: i16, aim_y: i16) -> Result<FireOutcome> {
    live(raid)?; alive(s)?;
    let r = raid.rules;
    finish_reload(raid, s);
    require!(fire_tick <= raid.tick && fire_tick + r.max_fire_lag_ticks as u32 >= raid.tick, GameError::StaleTick);
    let slot = s.active as usize;
    let w = s.weapons[slot];
    require!(w != NONE && !s.reloading && raid.tick >= s.next_fire, GameError::WeaponBusy);
    require!(s.ammo[slot] > 0, GameError::NoAmmo);
    let ws = r.weapons[w as usize];
    s.ammo[slot] -= 1;
    s.next_fire = raid.tick + ws.cooldown_ticks as u32;
    if aim_x != 0 || aim_y != 0 { s.aim_x = aim_x; s.aim_y = aim_y; }
    let Some(t) = target else { return Ok(FireOutcome::default()) };
    if t.status != Status::Alive as u8 || t.index == s.index { return Ok(FireOutcome::default()); }
    let (sx, sy) = pos_at(s, fire_tick);
    let (tx, ty) = pos_at(t, fire_tick);
    let d = dist(sx, sy, tx, ty) as i64;
    if d > ws.range_cm as i64 || !los(sx, sy, tx, ty, &raid.doors) { return Ok(FireOutcome::default()); }
    // Perpendicular distance from target to the aim ray, target must be in front.
    let (ax, ay) = (aim_x as i64, aim_y as i64);
    let alen = isqrt((ax * ax + ay * ay) as u64) as i64;
    if alen == 0 { return Ok(FireOutcome::default()); }
    let (vx, vy) = ((tx - sx) as i64, (ty - sy) as i64);
    let along = (vx * ax + vy * ay) / alen;
    if along < 0 { return Ok(FireOutcome::default()); }
    let perp = (vx * ay - vy * ax).abs() / alen;
    let width = r.hit_radius_cm as i64 + r.hit_tolerance_cm as i64 + ws.spread_cm_per_m as i64 * d / 100;
    if perp > width { return Ok(FireOutcome::default()); }
    let pellets = if ws.pellets > 1 {
        // Falloff: all pellets at point blank, fewer with distance (at least 1).
        (((ws.pellets as i64) * (ws.range_cm as i64 - d) + ws.range_cm as i64 - 1) / ws.range_cm as i64).max(1) as u32
    } else { 1 };
    let dmg = ws.damage as u32 * pellets;
    let killed = damage(t, dmg, Cause::Shot, s.index, raid.tick);
    if killed { s.kills = s.kills.saturating_add(1); }
    Ok(FireOutcome { hit: true, damage: dmg, killed })
}

// ------------------------------------------------------------------ crates, bags, pouches

pub fn crate_pos(raid: &Raid, i: usize) -> (i32, i32) { tile_centre(CRATE_SPAWNS[raid.crates[i].spawn as usize]) }

pub fn start_open(raid: &Raid, p: &mut PlayerState, crate_idx: u8) -> Result<()> {
    live(raid)?; alive(p)?;
    let i = crate_idx as usize;
    require!(i < raid.crate_count as usize, GameError::BadIndex);
    require!(!raid.crates[i].opened, GameError::CrateOpened);
    let (cx, cy) = crate_pos(raid, i);
    require!(dist(p.x, p.y, cx, cy) <= raid.rules.interact_cm as u64, GameError::TooFar);
    p.opening = crate_idx;
    p.open_start = raid.tick;
    p.last_noise_tick = raid.tick; // opening makes noise
    Ok(())
}

/// Puts `item` in the first free bag slot, else in `pouch` (dropped at the player's feet).
fn stash(raid: &mut Raid, p: &mut PlayerState, bag: &mut Bag, pouch: Option<(&mut Pouch, usize)>, item: Item) -> Result<()> {
    if item.is_empty() { return Ok(()); }
    if let Some(s) = bag.items.iter_mut().find(|s| s.is_empty()) { *s = item; p.bag_nonempty = true; return Ok(()); }
    let (pouch, idx) = pouch.ok_or(GameError::BagFull)?;
    put_in_pouch(raid, p, pouch, idx, item)
}

fn put_in_pouch(raid: &mut Raid, p: &PlayerState, pouch: &mut Pouch, idx: usize, item: Item) -> Result<()> {
    require!(idx < POUCH_COUNT, GameError::BadIndex);
    let pos = &mut raid.pouches[idx];
    if pos.nonempty {
        require!(dist(p.x, p.y, pos.x, pos.y) <= raid.rules.interact_cm as u64, GameError::PouchElsewhere);
    } else {
        pos.x = p.x; pos.y = p.y;
    }
    let s = pouch.items.iter_mut().find(|s| s.is_empty()).ok_or(GameError::BagFull)?;
    *s = item;
    pos.nonempty = true;
    Ok(())
}

pub fn finish_open(raid: &mut Raid, secret: &RaidSecret, p: &mut PlayerState, bag: &mut Bag, pouch: Option<(&mut Pouch, usize)>) -> Result<()> {
    live(raid)?; alive(p)?;
    let i = p.opening as usize;
    require!(p.opening != NONE && i < raid.crate_count as usize, GameError::NotOpening);
    require!(raid.tick >= p.open_start + raid.rules.crate_open_ticks as u32, GameError::OpenNotDone);
    require!(p.last_damage_tick == 0 || p.last_damage_tick < p.open_start, GameError::OpenNotDone);
    let (cx, cy) = crate_pos(raid, i);
    require!(dist(p.x, p.y, cx, cy) <= raid.rules.interact_cm as u64 + 50, GameError::OpenNotDone);
    require!(!raid.crates[i].opened, GameError::CrateOpened);
    require!(secret.ready, GameError::BadState);
    let li = secret.crate_item[i] as usize;
    let loot = Item { kind: ItemKind::Loot as u8, tier: raid.loot_tiers[li], value: raid.loot_values[li] };
    let extra = secret.crate_extra[i];
    // Room check first so a crate is never half-emptied.
    let free = bag.items.iter().filter(|s| s.is_empty()).count();
    let need = 1 + (extra != 0 && extra < EXTRA_WEAPON_BASE) as usize;
    let mut pouch = pouch;
    if free < need {
        let (pch, _) = pouch.as_ref().ok_or(GameError::BagFull)?;
        let pfree = pch.items.iter().filter(|s| s.is_empty()).count();
        require!(free + pfree >= need, GameError::BagFull);
    }
    stash(raid, p, bag, pouch.as_mut().map(|(a, b)| (&mut **a, *b)), loot)?;
    if extra >= EXTRA_WEAPON_BASE {
        let w = extra - EXTRA_WEAPON_BASE;
        p.weapons[1] = w;
        p.ammo[1] = raid.rules.weapons[w as usize].magazine;
    } else if extra != 0 {
        stash(raid, p, bag, pouch.as_mut().map(|(a, b)| (&mut **a, *b)), Item { kind: extra, tier: 0, value: 0 })?;
    }
    raid.crates[i].opened = true;
    raid.crates[i].opened_by = p.index;
    p.opening = NONE;
    p.crates_opened = p.crates_opened.saturating_add(1);
    Ok(())
}

pub fn drop_item(raid: &mut Raid, p: &mut PlayerState, bag: &mut Bag, pouch: &mut Pouch, pouch_idx: usize, slot: usize) -> Result<()> {
    live(raid)?; alive(p)?;
    require!(slot < BAG_SLOTS, GameError::BadIndex);
    let item = bag.items[slot];
    require!(!item.is_empty(), GameError::EmptySlot);
    put_in_pouch(raid, p, pouch, pouch_idx, item)?;
    bag.items[slot] = Item::default();
    p.bag_nonempty = bag.items.iter().any(|s| !s.is_empty());
    p.dropped_tick = raid.tick;
    Ok(())
}

/// Moves items from `src` into the bag, most valuable first, until the bag is full.
fn take_best(bag: &mut Bag, src: &mut [Item]) -> usize {
    let mut moved = 0;
    loop {
        let Some(free) = bag.items.iter().position(|s| s.is_empty()) else { break };
        let mut best: Option<usize> = None;
        for (k, it) in src.iter().enumerate() {
            if it.is_empty() { continue; }
            let better = match best { None => true, Some(b) => (it.loot_value(), it.kind) > (src[b].loot_value(), src[b].kind) };
            if better { best = Some(k); }
        }
        let Some(b) = best else { break };
        bag.items[free] = src[b];
        src[b] = Item::default();
        moved += 1;
    }
    moved
}

/// Loot a dead player's bag where they fell.
pub fn pickup_body(raid: &Raid, p: &mut PlayerState, bag: &mut Bag, victim: &mut PlayerState, victim_bag: &mut Bag) -> Result<usize> {
    live(raid)?; alive(p)?;
    require!(victim.status == Status::Dead as u8, GameError::TargetAlive);
    require!(dist(p.x, p.y, victim.x, victim.y) <= raid.rules.interact_cm as u64, GameError::TooFar);
    let n = take_best(bag, &mut victim_bag.items);
    p.bag_nonempty = bag.items.iter().any(|s| !s.is_empty());
    victim.bag_nonempty = victim_bag.items.iter().any(|s| !s.is_empty());
    Ok(n)
}

pub fn pickup_pouch(raid: &mut Raid, p: &mut PlayerState, bag: &mut Bag, pouch: &mut Pouch, idx: usize) -> Result<usize> {
    live(raid)?; alive(p)?;
    require!(idx < POUCH_COUNT, GameError::BadIndex);
    let pos = raid.pouches[idx];
    require!(pos.nonempty, GameError::EmptySlot);
    require!(dist(p.x, p.y, pos.x, pos.y) <= raid.rules.interact_cm as u64, GameError::TooFar);
    let n = take_best(bag, &mut pouch.items);
    raid.pouches[idx].nonempty = pouch.items.iter().any(|s| !s.is_empty());
    p.bag_nonempty = bag.items.iter().any(|s| !s.is_empty());
    Ok(n)
}

pub fn use_item(raid: &mut Raid, p: &mut PlayerState, bag: &mut Bag, slot: usize) -> Result<()> {
    live(raid)?; alive(p)?;
    require!(slot < BAG_SLOTS, GameError::BadIndex);
    let it = bag.items[slot];
    let r = raid.rules;
    let t = raid.tick;
    match it.kind {
        k if k == ItemKind::Flashbang as u8 => {
            let c = &mut raid.collector;
            let near = dist(p.x, p.y, c.x, c.y) <= r.flash_cm as u64;
            let awake = c.state != CState::Asleep as u8;
            let stun = near && awake && t >= c.immune_until && c.state != CState::Stunned as u8;
            if stun {
                c.state = CState::Stunned as u8;
                c.stun_until = t + r.collector_stun_ticks as u32;
                c.immune_until = c.stun_until + r.collector_stun_immune_ticks as u32;
            }
            raid.flash = Flash { x: p.x, y: p.y, tick: t, by: p.index, stunned: stun };
        }
        k if k == ItemKind::Armour as u8 => { p.armour = (p.armour + r.armour_plate).min(r.armour_max); }
        k if k == ItemKind::Medkit as u8 => { p.heal_left = r.medkit_hp; p.heal_until = t + r.medkit_ticks as u32; }
        _ => return err!(GameError::EmptySlot),
    }
    bag.items[slot] = Item::default();
    p.bag_nonempty = bag.items.iter().any(|s| !s.is_empty());
    Ok(())
}

pub fn toggle_door(raid: &mut Raid, p: &PlayerState, others: &[(i32, i32)], door: usize) -> Result<()> {
    live(raid)?; alive(p)?;
    require!(door < DOOR_COUNT, GameError::BadIndex);
    require!(raid.doors[door] != DOOR_BROKEN, GameError::DoorBroken);
    let (dx, dy) = door_centre(door);
    require!(dist(p.x, p.y, dx, dy) <= raid.rules.interact_cm as u64, GameError::TooFar);
    if raid.doors[door] == DOOR_OPEN {
        // Don't close a door on someone (player boxes or the Collector).
        let d = DOORS[door];
        let blocked = |x: i32, y: i32| {
            [(d.0, d.1), (d.2, d.3)].iter().any(|(tx, ty)| {
                let (cx, cy) = tile_centre((*tx, *ty));
                (x - cx).abs() < TILE / 2 + PLAYER_HALF && (y - cy).abs() < TILE / 2 + PLAYER_HALF
            })
        };
        require!(!blocked(p.x, p.y) && !others.iter().any(|(x, y)| blocked(*x, *y)), GameError::DoorBlocked);
        raid.doors[door] = DOOR_CLOSED;
    } else {
        raid.doors[door] = DOOR_OPEN;
    }
    Ok(())
}

// ------------------------------------------------------------------ extraction

pub fn exits_open(raid: &Raid) -> bool { raid.tick >= raid.rules.exits_open_tick as u32 }
pub fn exit_pos(raid: &Raid, k: usize) -> (i32, i32) { tile_centre(EXITS[raid.exits[k] as usize]) }

pub fn start_extract(raid: &Raid, p: &mut PlayerState, k: u8) -> Result<()> {
    live(raid)?; alive(p)?;
    require!(exits_open(raid), GameError::ExitsClosed);
    require!((k as usize) < EXIT_COUNT, GameError::BadIndex);
    let (ex, ey) = exit_pos(raid, k as usize);
    require!(dist(p.x, p.y, ex, ey) <= raid.rules.exit_radius_cm as u64, GameError::NotInExit);
    p.extract_exit = k;
    p.extract_start = raid.tick;
    Ok(())
}

/// Completes extraction: 5 s in the exit with no damage taken since starting.
pub fn finish_extract(raid: &Raid, p: &mut PlayerState) -> Result<()> {
    live(raid)?; alive(p)?;
    require!(p.extract_exit != NONE, GameError::NotInExit);
    require!(raid.tick >= p.extract_start + raid.rules.extract_ticks as u32, GameError::ExtractNotDone);
    require!(p.last_damage_tick == 0 || p.last_damage_tick < p.extract_start, GameError::ExtractNotDone);
    let (ex, ey) = exit_pos(raid, p.extract_exit as usize);
    require!(dist(p.x, p.y, ex, ey) <= raid.rules.exit_radius_cm as u64 + 30, GameError::ExtractNotDone);
    p.status = Status::Extracted as u8;
    Ok(())
}

// ------------------------------------------------------------------ tick: storm, Collector, clock

pub fn in_storm_safe(raid: &Raid, x: i32, y: i32) -> bool { dist2(x, y, raid.storm.cx, raid.storm.cy) <= (raid.storm.r as u64).pow(2) }

/// Advances the world one tick. `bag_values[i]` is player i's bag value (read from private
/// accounts by the caller). Returns false if called too early (anti speed-up) or not live.
pub fn tick(raid: &mut Raid, players: &mut [&mut PlayerState], bag_values: &[u64], log: Option<&mut RaidLog>, slot: u64) -> bool {
    if raid.state != RaidState::Live as u8 { return false; }
    if raid.tick > 0 && slot < raid.last_tick_slot + raid.rules.min_tick_slots as u64 { return false; }
    raid.last_tick_slot = slot;
    raid.tick += 1;
    let t = raid.tick;
    let r = raid.rules;

    // Storm shrink.
    if t >= raid.storm.next_shrink_tick {
        let s = &mut raid.storm;
        s.cx = s.ncx; s.cy = s.ncy; s.r = s.nr;
        s.shrinks += 1;
        s.next_shrink_tick = t + r.storm_interval_ticks as u32;
        plan_next_storm(raid);
    }
    // Once per second: storm damage. Every tick: healing.
    let mut log = log;
    for p in players.iter_mut() {
        if p.status != Status::Alive as u8 { continue; }
        if p.heal_left > 0 && t % 3 == 0 {
            let h = 2u8.min(p.heal_left);
            p.hp = (p.hp + h).min(r.health);
            p.heal_left -= h;
        }
        if t % 20 == 0 && raid.storm.shrinks > 0 && !in_storm_safe(raid, p.x, p.y) {
            let dps = r.storm_dps as u32 + r.storm_dps_step as u32 * (raid.storm.shrinks as u32 - 1);
            if damage(p, dps, Cause::Storm, NONE, t) {
                if let Some(l) = log.as_deref_mut() { log_kill(l, Kill { tick: t, killer: NONE, victim: p.index, cause: Cause::Storm as u8, weapon: NONE, bag_dropped: p.bag_nonempty }); }
            }
        }
    }
    if r.collector_enabled && t >= r.collector_wake_tick as u32 {
        collector_step(raid, players, bag_values, log.as_deref_mut());
    }
    if t % 40 == 0 {
        if let Some(l) = log.as_deref_mut() {
            if (l.path_len as usize) < PATH_SAMPLES {
                let c = raid.collector;
                l.path[l.path_len as usize] = (((c.x / 10) as u32) << 16) | ((c.y / 10) as u32 & 0xffff);
                l.path_len += 1;
            }
        }
    }
    // Masks and end.
    let mut alive = 0u8;
    let mut ext = 0u8;
    for p in players.iter() {
        if p.status == Status::Alive as u8 { alive |= bit(p.index as usize); }
        if p.status == Status::Extracted as u8 { ext |= bit(p.index as usize); }
    }
    raid.alive_mask = alive;
    raid.extracted_mask = ext;
    if t >= r.raid_end_tick as u32 || alive == 0 {
        raid.state = RaidState::Ended as u8;
        raid.ended_tick = t;
    }
    true
}

fn collector_speed(raid: &Raid, lunge: bool) -> i32 {
    let r = raid.rules;
    let base = if lunge { r.collector_lunge_cm_s } else { r.collector_cm_s } as i32;
    let cm_s = base * (100 + r.collector_step_pct as i32 * raid.storm.shrinks as i32) / 100;
    cm_s * r.tick_ms as i32 / 1000
}

/// Choose the target: richest living bag; only switch if the new one is >= 10% richer.
/// No loot anywhere: nearest recent sprint noise within earshot. Ties broken by the VRF seed.
fn pick_target(raid: &Raid, players: &[&mut PlayerState], bag_values: &[u64]) -> u8 {
    let r = raid.rules;
    let t = raid.tick;
    let c = raid.collector;
    let alive = |i: usize| players.get(i).map_or(false, |p| p.status == Status::Alive as u8);
    let mut best: Option<(u64, u64, usize)> = None; // (value, tiebreak, idx)
    for (i, p) in players.iter().enumerate() {
        if p.status != Status::Alive as u8 { continue; }
        let v = bag_values.get(i).copied().unwrap_or(0);
        if v == 0 { continue; }
        let tb = rand(&raid.seed, b"tie", t ^ ((i as u32) << 24));
        if best.map_or(true, |(bv, btb, _)| (v, tb) > (bv, btb)) { best = Some((v, tb, i)); }
    }
    if let Some((bv, _, bi)) = best {
        let cur = c.target as usize;
        if c.target != NONE && alive(cur) && cur != bi {
            let cv = bag_values.get(cur).copied().unwrap_or(0);
            if cv > 0 && (bv as u128) * 100 < (cv as u128) * (100 + r.collector_switch_pct as u128) { return c.target; }
        }
        return bi as u8;
    }
    // No loot: follow noise.
    let mut nearest: Option<(u64, usize)> = None;
    for (i, p) in players.iter().enumerate() {
        if p.status != Status::Alive as u8 || p.last_noise_tick == 0 || t.saturating_sub(p.last_noise_tick) > r.noise_memory_ticks as u32 { continue; }
        let d = dist(c.x, c.y, p.x, p.y);
        if d <= r.noise_cm as u64 && nearest.map_or(true, |(nd, _)| d < nd) { nearest = Some((d, i)); }
    }
    nearest.map_or(NONE, |(_, i)| i as u8)
}

fn collector_step(raid: &mut Raid, players: &mut [&mut PlayerState], bag_values: &[u64], log: Option<&mut RaidLog>) {
    let r = raid.rules;
    let t = raid.tick;
    if raid.collector.state == CState::Asleep as u8 {
        raid.collector.state = CState::Idle as u8;
        raid.collector.last_retarget = 0;
    }
    if raid.collector.state == CState::Stunned as u8 {
        if t < raid.collector.stun_until { return; }
        raid.collector.state = CState::Hunt as u8; // resume on the same target
    }
    // Retarget every 3 s, or when the target is gone or dropped loot.
    let tgt = raid.collector.target as usize;
    let target_gone = raid.collector.target == NONE || players.get(tgt).map_or(true, |p| p.status != Status::Alive as u8);
    let dropped = !target_gone && players[tgt].dropped_tick > raid.collector.last_retarget;
    if target_gone || dropped || t >= raid.collector.last_retarget + r.collector_retarget_ticks as u32 {
        let nt = pick_target(raid, players, bag_values);
        if nt != raid.collector.target {
            raid.collector.target = nt;
            if raid.collector.state == CState::LockOn as u8 || raid.collector.state == CState::Lunge as u8 { raid.collector.state = CState::Hunt as u8; }
        }
        raid.collector.last_retarget = t;
        if nt == NONE { raid.collector.state = CState::Idle as u8; } else if raid.collector.state == CState::Idle as u8 { raid.collector.state = CState::Hunt as u8; }
    }
    let c = raid.collector;
    let (gx, gy) = if c.target == NONE {
        tile_centre(HOTSPOTS[(t / 400) as usize % HOTSPOTS.len()]) // patrol the hotspots
    } else {
        let p = &players[c.target as usize];
        (p.x, p.y)
    };
    // Lock-on / lunge state machine.
    let dtarget = dist(c.x, c.y, gx, gy);
    let mut state = c.state;
    if c.target != NONE {
        if state == CState::Hunt as u8 && dtarget <= r.collector_lock_cm as u64 {
            state = CState::LockOn as u8;
            raid.collector.lock_start = t;
        } else if state == CState::LockOn as u8 {
            if dtarget > r.collector_lock_cm as u64 * 3 / 2 { state = CState::Hunt as u8; }
            else if t >= raid.collector.lock_start + r.collector_lock_ticks as u32 { state = CState::Lunge as u8; raid.collector.lunge_until = t + r.collector_lunge_ticks as u32; }
        } else if state == CState::Lunge as u8 && t >= raid.collector.lunge_until {
            state = CState::Hunt as u8;
            let p = &mut players[c.target as usize];
            p.collector_escapes = p.collector_escapes.saturating_add(1);
        }
    }
    raid.collector.state = state;
    let step = collector_speed(raid, state == CState::Lunge as u8);
    // Path: straight if visible, else along the waypoint graph.
    let (wx, wy) = if los(c.x, c.y, gx, gy, &[DOOR_OPEN; 10]) {
        (gx, gy)
    } else {
        let cw = tile_waypoint(c.x, c.y);
        let gw = tile_waypoint(gx, gy);
        if cw == gw { (gx, gy) } else {
            let nh = next_hop(cw, gw);
            let (nx, ny) = waypoint(nh);
            if los(c.x, c.y, nx, ny, &[DOOR_OPEN; 10]) { (nx, ny) } else { waypoint(cw) }
        }
    };
    let (sx, sy) = step_toward(c.x, c.y, wx, wy, step);
    // Slide along walls (doors count as passable here; they're handled just below).
    let (mut nx, mut ny) = slide_move(c.x, c.y, sx - c.x, sy - c.y, &[DOOR_OPEN; 10]);
    // Doors: a closed door holds it for 1.5 s, then it breaks through and the door stays broken.
    if let Some(di) = door_at(nx.div_euclid(TILE), ny.div_euclid(TILE)) {
        if raid.doors[di] == DOOR_CLOSED {
            if raid.collector.door != di as u8 { raid.collector.door = di as u8; raid.collector.door_until = t + r.collector_door_ticks as u32; }
            if t < raid.collector.door_until { nx = c.x; ny = c.y; } else { raid.doors[di] = DOOR_BROKEN; raid.collector.door = NONE; }
        }
    }
    // Exits: it waits at the edge while its target is extracting there.
    if c.target != NONE {
        let p = &players[c.target as usize];
        if p.extract_exit != NONE {
            let (ex, ey) = exit_pos(raid, p.extract_exit as usize);
            if dist(nx, ny, ex, ey) < (r.exit_radius_cm as u64 + 100) { nx = c.x; ny = c.y; }
        }
    }
    // During the warning it closes in but doesn't step onto the target.
    if c.target != NONE && state == CState::LockOn as u8 {
        let p = &players[c.target as usize];
        if dist(nx, ny, p.x, p.y) < r.collector_catch_cm as u64 + 50 { nx = c.x; ny = c.y; }
    }
    raid.collector.x = nx;
    raid.collector.y = ny;
    // Catch: touching the target (1 m) = out instantly, but only once the 2 s lock-on warning has
    // run out (Lunge). Waking next to someone, or brushing past in Hunt, never kills without warning.
    if c.target != NONE && raid.collector.state == CState::Lunge as u8 {
        let p = &mut players[c.target as usize];
        if p.status == Status::Alive as u8 && dist(nx, ny, p.x, p.y) <= r.collector_catch_cm as u64 {
            kill(p, Cause::Collector, t);
            raid.collector.kills = raid.collector.kills.saturating_add(1);
            if let Some(l) = log { log_kill(l, Kill { tick: t, killer: NONE, victim: p.index, cause: Cause::Collector as u8, weapon: NONE, bag_dropped: p.bag_nonempty }); }
            raid.collector.target = NONE;
            raid.collector.state = CState::Idle as u8;
        }
    }
}

// ------------------------------------------------------------------ settlement math

/// What a player is paid at settle: their bag's loot value if they extracted (bots are never paid;
/// their loot rolls over). Points-mode raids pay nothing in tokens.
pub fn payout_for(raid: &Raid, p: &PlayerState, bag: &Bag) -> u64 {
    if raid.points_mode || p.is_bot || p.status != Status::Extracted as u8 { return 0; }
    bag.value()
}
