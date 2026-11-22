//! Rule tests: every number here comes from Rules::prd_defaults() (PRD "Raid rules").
mod common;
use common::*;
use dead_drop_game::geom::*;
use dead_drop_game::sim;
use dead_drop_game::state::*;

fn world(n: usize) -> World { World::new(n, 1_000_000, 0, Rules::prd_defaults(), 42) }
fn place(w: &mut World, i: usize, x: i32, y: i32) {
    let p = &mut w.players[i];
    p.x = x; p.y = y;
    p.hist = [PosSample { tick: w.raid.tick, x, y }; HIST];
}
fn advance(w: &mut World, ticks: u32) { for _ in 0..ticks { w.tick(); } }

#[test]
fn speed_cap_and_bank() {
    let mut w = world(2);
    w.calm();
    place(&mut w, 0, 3200, 3000);
    advance(&mut w, 100);
    let (x0, y0) = (w.players[0].x, w.players[0].y);
    // Asking for 10 m in one frame only moves move_bank_ticks (6) worth of walking: 6 * 20 cm.
    w.input(0, 1000, 0, false).unwrap();
    assert_eq!(dist(x0, y0, w.players[0].x, w.players[0].y), 120);
    // Spamming inputs in the same tick gives no extra distance (bank is empty).
    let x1 = w.players[0].x;
    for _ in 0..20 { w.input(0, 1000, 0, true).unwrap(); }
    assert_eq!(w.players[0].x, x1);
    // Sprinting one tick later: 30 cm.
    advance(&mut w, 1);
    w.input(0, 1000, 0, true).unwrap();
    assert_eq!(w.players[0].x, x1 + 30);
    assert_eq!(w.players[0].last_noise_tick, w.raid.tick, "sprinting makes noise");
}

#[test]
fn walls_block_movement() {
    let mut w = world(2);
    w.calm();
    place(&mut w, 0, 150, 3000); // next to the west outer wall
    for _ in 0..50 { advance(&mut w, 1); let _ = w.input(0, -100, 0, true); }
    assert!(w.players[0].x >= 100 + PLAYER_HALF, "x={}", w.players[0].x);
}

#[test]
fn replays_and_stale_ticks_rejected() {
    let mut w = world(2);
    w.calm();
    advance(&mut w, 20);
    let t = w.raid.tick;
    sim::apply_input(&w.raid, &mut w.players[0], t, 5, 10, 0, false, 1, 0).unwrap();
    assert!(sim::apply_input(&w.raid, &mut w.players[0], t, 5, 10, 0, false, 1, 0).is_err(), "same counter");
    assert!(sim::apply_input(&w.raid, &mut w.players[0], t, 4, 10, 0, false, 1, 0).is_err(), "older counter");
    assert!(sim::apply_input(&w.raid, &mut w.players[0], t - 11, 6, 10, 0, false, 1, 0).is_err(), "too old tick");
    assert!(sim::apply_input(&w.raid, &mut w.players[0], t + 3, 7, 10, 0, false, 1, 0).is_err(), "future tick");
    sim::apply_input(&w.raid, &mut w.players[0], t - 10, 8, 10, 0, false, 1, 0).unwrap();
}

#[test]
fn hitscan_with_latency_tolerance() {
    let mut w = world(2);
    w.calm();
    advance(&mut w, 10);
    place(&mut w, 0, 3200, 2400);
    place(&mut w, 1, 3200 + 800, 2400); // 8 m east, clear line in the hall
    let fire_tick = w.raid.tick;
    // Target moves 1.2 m north after the shot was fired (they saw an old position).
    advance(&mut w, 3);
    w.players[1].y -= 120;
    let t = w.raid.tick;
    let r = { let (a, b) = two(&mut w.players, 0, 1); sim::fire(&w.raid, a, Some(b), fire_tick, 100, 0).unwrap() };
    assert!(r.hit && r.damage == 20, "pistol shot at the fire-tick position should hit: {r:?}");
    assert_eq!(w.players[1].hp, 80);
    // Cooldown (3/s = 7 ticks)
    let r2 = { let (a, b) = two(&mut w.players, 0, 1); sim::fire(&w.raid, a, Some(b), t, 100, 0) };
    assert!(r2.is_err(), "fire rate cap");
    advance(&mut w, 7);
    // Aim 30 degrees off: miss.
    let t = w.raid.tick;
    let r3 = { let (a, b) = two(&mut w.players, 0, 1); sim::fire(&w.raid, a, Some(b), t, 87, 50).unwrap() };
    assert!(!r3.hit);
    // Out of range (pistol 12 m).
    advance(&mut w, 7);
    place(&mut w, 1, 3200 + 1300, 2400);
    let t = w.raid.tick;
    let r4 = { let (a, b) = two(&mut w.players, 0, 1); sim::fire(&w.raid, a, Some(b), t, 100, 0).unwrap() };
    assert!(!r4.hit);
    // Fire tick too old is rejected outright.
    advance(&mut w, 7);
    let t = w.raid.tick;
    assert!({ let (a, b) = two(&mut w.players, 0, 1); sim::fire(&w.raid, a, Some(b), t - 7, 100, 0) }.is_err());
}

#[test]
fn walls_block_shots() {
    let mut w = world(2);
    w.calm();
    advance(&mut w, 10);
    place(&mut w, 0, 1000, 700);  // NW room, north of the cover wall (row 8)
    place(&mut w, 1, 1000, 1000); // south of it
    let t = w.raid.tick;
    let r = { let (a, b) = two(&mut w.players, 0, 1); sim::fire(&w.raid, a, Some(b), t, 0, 100).unwrap() };
    assert!(!r.hit);
}

#[test]
fn armour_absorbs_first_and_death_leaves_bag() {
    let mut p = PlayerState { status: Status::Alive as u8, hp: 100, armour: 25, ..Default::default() };
    assert!(!sim::damage(&mut p, 40, Cause::Shot, 1, 5));
    assert_eq!((p.armour, p.hp), (0, 85));
    assert!(sim::damage(&mut p, 200, Cause::Shot, 1, 6));
    assert_eq!(p.status, Status::Dead as u8);
}

#[test]
fn crate_takes_two_seconds_and_damage_cancels() {
    let mut w = world(2);
    w.calm();
    advance(&mut w, 5);
    let (cx, cy) = sim::crate_pos(&w.raid, 0);
    place(&mut w, 0, cx, cy);
    w.start_open(0, 0).unwrap();
    advance(&mut w, 39);
    assert!(w.finish_open(0, 0).is_err(), "needs 40 ticks");
    advance(&mut w, 1);
    // Got hit during the channel: cancelled.
    let t = w.raid.tick;
    sim::damage(&mut w.players[0], 5, Cause::Shot, 1, t);
    assert!(w.finish_open(0, 0).is_err());
    // Restart and finish cleanly.
    advance(&mut w, 1);
    w.start_open(0, 0).unwrap();
    advance(&mut w, 40);
    w.finish_open(0, 0).unwrap();
    let expect = w.raid.loot_values[w.secret.crate_item[0] as usize];
    assert_eq!(w.bags[0].value(), expect, "bag holds exactly the crate's VRF item");
    assert!(w.players[0].bag_nonempty);
    assert!(w.raid.crates[0].opened);
    assert!(w.start_open(0, 0).is_err(), "can't open twice");
}

#[test]
fn full_bag_overflows_into_pouch_and_pouch_must_be_near() {
    let mut w = world(2);
    w.calm();
    advance(&mut w, 5);
    for s in 0..BAG_SLOTS { w.bags[0].items[s] = Item { kind: ItemKind::Medkit as u8, tier: 0, value: 0 }; }
    let (cx, cy) = sim::crate_pos(&w.raid, 1);
    place(&mut w, 0, cx, cy);
    w.start_open(0, 1).unwrap();
    advance(&mut w, 40);
    w.finish_open(0, 0).unwrap();
    assert!(w.raid.pouches[0].nonempty);
    assert!(w.pouches[0].value() > 0);
    // Walk away: can't add to that pouch from across the map.
    place(&mut w, 0, cx + 2000, cy);
    assert!(w.drop_item(0, 0, 0).is_err());
    assert!(w.drop_item(0, 0, 1).is_ok(), "second pouch can be dropped elsewhere");
}

#[test]
fn extraction_rules() {
    let mut w = world(2);
    w.calm();
    let (ex, ey) = sim::exit_pos(&w.raid, 0);
    place(&mut w, 0, ex, ey);
    advance(&mut w, 10);
    assert!(sim::start_extract(&w.raid, &mut w.players[0], 0).is_err(), "exits closed before 1:30");
    while w.raid.tick < 1800 { w.tick(); }
    sim::start_extract(&w.raid, &mut w.players[0], 0).unwrap();
    advance(&mut w, 99);
    assert!(w.extract(0).is_err(), "5 s needed");
    let t = w.raid.tick;
    w.players[0].last_damage_tick = t; // took damage: cancelled
    advance(&mut w, 1);
    assert!(w.extract(0).is_err());
    w.players[0].last_damage_tick = 0;
    sim::start_extract(&w.raid, &mut w.players[0], 0).unwrap();
    advance(&mut w, 100);
    w.extract(0).unwrap();
    assert_eq!(w.players[0].status, Status::Extracted as u8);
}

#[test]
fn storm_damage_matches_config() {
    let mut w = world(2);
    w.raid.rules.collector_enabled = false;
    // Player 1 stays at the storm centre (alive inside) so the raid keeps running.
    let keep_inside = |w: &mut World| { let (cx, cy) = (w.raid.storm.cx, w.raid.storm.cy); w.players[1].x = cx; w.players[1].y = cy; w.players[1].hp = 100; };
    place(&mut w, 0, 150, 150); // far corner, will be outside after the first shrink
    while w.raid.storm.shrinks == 0 { keep_inside(&mut w); w.tick(); }
    assert!(!sim::in_storm_safe(&w.raid, 150, 150));
    let hp0 = w.players[0].hp;
    for _ in 0..20 { keep_inside(&mut w); w.tick(); }
    assert_eq!(hp0 - w.players[0].hp, 5, "5 per s after the first shrink");
    w.players[0].hp = 100;
    while w.raid.storm.shrinks == 1 { keep_inside(&mut w); w.players[0].hp = 100; w.tick(); }
    let hp1 = w.players[0].hp;
    for _ in 0..20 { keep_inside(&mut w); w.tick(); }
    assert_eq!(hp1 - w.players[0].hp, 10, "+5 per s for each shrink after the first");
    assert_eq!(w.raid.storm.r, 4526 * 75 / 100 * 75 / 100);
}

#[test]
fn tick_cannot_be_sped_up() {
    let mut w = world(2);
    let t0 = w.raid.tick;
    let slot = w.slot;
    let values = vec![0u64; 2];
    let mut refs: Vec<&mut PlayerState> = w.players.iter_mut().collect();
    assert!(sim::tick(&mut w.raid, &mut refs, &values, None, slot + 4));
    for _ in 0..10 { assert!(!sim::tick(&mut w.raid, &mut refs, &values, None, slot + 5), "same slot spam ignored"); }
    assert_eq!(w.raid.tick, t0 + 1);
}

#[test]
fn collector_wakes_targets_richest_with_hysteresis() {
    let mut w = world(3);
    w.no_storm();
    for (i, x) in [(0, 1000), (1, 5000), (2, 3200)] { place(&mut w, i, x, 3100); }
    w.bags[0].items[0] = Item { kind: ItemKind::Loot as u8, tier: 2, value: 100 };
    w.bags[1].items[0] = Item { kind: ItemKind::Loot as u8, tier: 2, value: 105 };
    while w.raid.tick < 1199 { w.tick(); }
    assert_eq!(w.raid.collector.state, CState::Asleep as u8);
    w.tick();
    assert_ne!(w.raid.collector.state, CState::Asleep as u8, "wakes at 1:00");
    assert_eq!(w.raid.collector.target, 1, "richest bag");
    // 0 becomes 9% richer than 1: no switch. 11% richer: switch (at the next 3 s check).
    w.bags[0].items[0].value = 114;
    while w.raid.tick < 1200 + 61 { w.tick(); }
    assert_eq!(w.raid.collector.target, 1);
    w.bags[0].items[0].value = 117;
    while w.raid.tick < 1200 + 122 { w.tick(); }
    assert_eq!(w.raid.collector.target, 0);
    // Target drops loot: immediate retarget (not waiting for the 3 s check).
    let alive2 = w.players[2].status == Status::Alive as u8;
    w.bags[2].items[0] = Item { kind: ItemKind::Loot as u8, tier: 1, value: 50 };
    w.bags[0].items[0].value = 1;
    w.players[0].dropped_tick = w.raid.tick;
    w.tick();
    assert_eq!(w.raid.collector.last_retarget, w.raid.tick, "retargeted immediately");
    if alive2 { assert_eq!(w.raid.collector.target, 2, "c={:?}", w.raid.collector); }
}

#[test]
fn collector_flashbang_stun_and_immunity() {
    let mut w = world(2);
    w.no_storm();
    while w.raid.tick < 1200 { w.tick(); }
    let c = w.raid.collector;
    place(&mut w, 0, c.x + 300, c.y);
    w.bags[0].items[0] = Item { kind: ItemKind::Flashbang as u8, tier: 0, value: 0 };
    w.bags[0].items[1] = Item { kind: ItemKind::Flashbang as u8, tier: 0, value: 0 };
    w.use_item(0, 0).unwrap();
    assert_eq!(w.raid.collector.state, CState::Stunned as u8);
    let (sx, sy) = (w.raid.collector.x, w.raid.collector.y);
    advance(&mut w, 59);
    assert_eq!((w.raid.collector.x, w.raid.collector.y), (sx, sy), "frozen for 3 s");
    advance(&mut w, 2);
    assert_ne!(w.raid.collector.state, CState::Stunned as u8);
    // Immune for 6 s after the stun.
    let c = w.raid.collector;
    place(&mut w, 0, c.x + 200, c.y);
    w.use_item(0, 1).unwrap();
    assert_ne!(w.raid.collector.state, CState::Stunned as u8);
    assert!(!w.raid.flash.stunned);
}

#[test]
fn collector_breaks_closed_doors_after_delay() {
    let mut w = world(2);
    w.no_storm();
    // Target in the NW room behind door 0; Collector in the hall just south of door 0.
    place(&mut w, 0, 1050, 1500);
    place(&mut w, 1, 6000, 6000);
    w.bags[0].items[0] = Item { kind: ItemKind::Loot as u8, tier: 1, value: 50 };
    w.raid.doors[4] = DOOR_OPEN; w.raid.doors[0] = DOOR_CLOSED; w.raid.doors[3] = DOOR_CLOSED;
    w.raid.collector.x = 1100; w.raid.collector.y = 2400;
    while w.raid.tick < 1200 { w.tick(); }
    let mut broke_at = None;
    let mut first_wait = None;
    for _ in 0..400 {
        w.tick();
        if w.raid.collector.door == 0 && first_wait.is_none() { first_wait = Some(w.raid.tick); }
        if w.raid.doors.iter().any(|d| *d == DOOR_BROKEN) { broke_at = Some(w.raid.tick); break; }
        if w.players[0].status != Status::Alive as u8 { break; }
    }
    let (a, b) = (first_wait.expect("collector reached a door"), broke_at.expect("door broken"));
    assert!(b - a >= 30, "held for 1.5 s ({a}..{b})");
}

#[test]
fn collector_catch_kills_and_bag_stays() {
    let mut w = world(2);
    w.no_storm();
    while w.raid.tick < 1199 { w.tick(); }
    w.bags[0].items[0] = Item { kind: ItemKind::Loot as u8, tier: 3, value: 400 };
    let c = w.raid.collector;
    place(&mut w, 0, c.x + 50, c.y);
    place(&mut w, 1, 6000, 6000);
    // Waking right next to the target never kills without the 2 s warning.
    w.tick();
    assert_eq!(w.players[0].status, Status::Alive as u8, "no instant kill at wake");
    for _ in 0..10 { w.tick(); assert_eq!(w.players[0].status, Status::Alive as u8); }
    assert_eq!(w.raid.collector.state, CState::LockOn as u8, "warning first");
    // Standing still through the warning: the lunge catches you.
    for _ in 0..60 { if w.players[0].status != Status::Alive as u8 { break; } w.tick(); }
    assert_eq!(w.players[0].status, Status::Dead as u8);
    assert_eq!(w.players[0].death_cause, Cause::Collector as u8);
    assert!(w.raid.tick >= 1200 + 40, "only after the 2 s lock-on (tick {})", w.raid.tick);
    assert_eq!(w.bags[0].value(), 400, "the bag drops where you fell");
    let (dx, dy) = (w.players[0].x, w.players[0].y);
    place(&mut w, 1, dx, dy);
    w.pickup_body(1, 0).unwrap();
    assert_eq!(w.bags[1].value(), 400);
}

#[test]
fn payouts_only_for_extracted_humans() {
    let mut w = World::new(3, 1_000_000, 0b100, Rules::prd_defaults(), 9);
    for i in 0..3 { w.bags[i].items[0] = Item { kind: ItemKind::Loot as u8, tier: 1, value: 10 }; }
    w.players[0].status = Status::Extracted as u8;
    w.players[1].status = Status::Dead as u8;
    w.players[2].status = Status::Extracted as u8; // bot
    assert_eq!(sim::payout_for(&w.raid, &w.players[0], &w.bags[0]), 10);
    assert_eq!(sim::payout_for(&w.raid, &w.players[1], &w.bags[1]), 0);
    assert_eq!(sim::payout_for(&w.raid, &w.players[2], &w.bags[2]), 0);
}

#[test]
fn loot_list_adds_up_and_vrf_is_deterministic() {
    for pool in [1u64, 7, 1_000_000, 68_000_000] {
        let a = World::new(8, pool, 0, Rules::prd_defaults(), 1);
        let b = World::new(8, pool, 0, Rules::prd_defaults(), 1);
        assert_eq!(a.raid.crate_count, 10, "8 players x 1.25");
        assert_eq!(a.raid.loot_values[..10].iter().sum::<u64>(), pool);
        assert_eq!(a.raid.loot_values, b.raid.loot_values);
        assert_eq!(a.secret.crate_item, b.secret.crate_item, "anyone can recompute crate contents from the two seeds");
    }
    let w = World::new(2, 0, 0, Rules::prd_defaults(), 3);
    assert!(w.raid.points_mode);
    assert_eq!(w.raid.crate_count, 3, "2 players x 1.25 rounded up");
}
