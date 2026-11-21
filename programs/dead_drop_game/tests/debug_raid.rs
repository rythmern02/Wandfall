mod common;
use common::*;
use dead_drop_game::state::*;
#[test]
#[ignore]
fn trace_one_raid() {
    let seed: u64 = std::env::var("SEED").ok().and_then(|s| s.parse().ok()).unwrap_or(1);
    let mut w = World::new(4, 1_000_000, 0, Rules::prd_defaults(), seed);
    let mut last = vec![0u8; 4];
    while w.raid.state == RaidState::Live as u8 {
        w.random_step(); w.tick();
        for i in 0..4 {
            let p = &w.players[i];
            if p.status != last[i] { println!("t={} p{} status={} cause={} hp={} pos=({},{}) storm r={} c=({},{}) collector=({},{}) st={} tgt={}", w.raid.tick, i, p.status, p.death_cause, p.hp, p.x, p.y, w.raid.storm.r, w.raid.storm.cx, w.raid.storm.cy, w.raid.collector.x, w.raid.collector.y, w.raid.collector.state, w.raid.collector.target); last[i] = p.status; }
        }
        if w.raid.tick % 600 == 0 { println!("t={} pos={:?} hp={:?} bagv={:?}", w.raid.tick, w.players.iter().map(|p| (p.x, p.y)).collect::<Vec<_>>(), w.players.iter().map(|p| p.hp).collect::<Vec<_>>(), w.bags.iter().map(|b| b.value()).collect::<Vec<_>>()); }
    }
    println!("ended t={}", w.raid.tick);
}
#[test]
#[ignore]
fn nav_probe() {
    use dead_drop_game::geom::*;
    for (x, y) in [(1053, 769), (1052, 928), (1050, 950)] {
        let w = tile_waypoint(x, y);
        let (wx, wy) = waypoint(w);
        println!("({x},{y}) tile=({},{}) wp={} at ({wx},{wy}) los={}", x / 100, y / 100, w, los(x, y, wx, wy, &[DOOR_OPEN; 10]));
    }
}
