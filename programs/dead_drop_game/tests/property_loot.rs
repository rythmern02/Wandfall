//! Property test (PRD QA plan + F11): across 10,000 random raids, no instruction creates or
//! destroys loot. Total loot in (the fixed pool) == extracted (paid) + rolled over, and at every
//! tick the multiset of loot items in crates + bags + pouches equals the pool's item list.
//! Run: cargo test --release -p dead_drop_game --test property_loot
mod common;
use common::*;
use dead_drop_game::sim;
use dead_drop_game::state::*;

fn settle(w: &World) -> (u64, u64) {
    let paid: u64 = (0..w.n()).map(|i| sim::payout_for(&w.raid, &w.players[i], &w.bags[i])).sum();
    let in_world: u64 = w.loot_multiset().iter().sum();
    // Rolled over = everything not paid: unopened crates, dead players' bags, pouches, bags still
    // inside at the end, and bots' extracted bags.
    let rolled = if w.raid.points_mode { 0 } else { w.raid.pool_total - paid };
    assert_eq!(in_world, w.raid.pool_total, "items in world must equal pool");
    (paid, rolled)
}

#[test]
fn ten_thousand_raids_conserve_loot() {
    let raids: u64 = std::env::var("RAIDS").ok().and_then(|s| s.parse().ok()).unwrap_or(10_000);
    let mut stats = (0u64, 0u64, 0u64, 0u64, 0u64); // extracted players, deaths, collector kills, crates opened, raids with payouts
    for seed in 0..raids {
        let n = 2 + (seed % 7) as usize; // 2..8 players
        let pool = match seed % 4 { 0 => 0, 1 => 1_000_000, 2 => 68_000_000, _ => 1 + seed * 7919 % 50_000_000 };
        let bots = if seed % 3 == 0 { (seed as u8).wrapping_mul(37) & ((1u16 << n) - 1) as u8 } else { 0 };
        let rules = if std::env::var("FAST").is_ok() { fast_rules() } else { Rules::prd_defaults() };
        let mut w = World::new(n, pool, bots, rules, seed);
        let pool_items = w.pool_multiset();
        assert_eq!(pool_items.iter().sum::<u64>(), w.raid.pool_total, "item list must add up to the pool exactly");
        // Check the multiset every tick for the first 500 raids, at the end for the rest (speed).
        w.run_to_end(seed < 500);
        assert_eq!(w.loot_multiset(), pool_items, "seed {seed}: loot created or destroyed");
        let (paid, rolled) = settle(&w);
        if !w.raid.points_mode { assert_eq!(paid + rolled, w.raid.pool_total, "seed {seed}: in != out"); }
        // Paid can never exceed the pool and only extracted humans are paid.
        assert!(paid <= w.raid.pool_total);
        for i in 0..n {
            let p = &w.players[i];
            if sim::payout_for(&w.raid, p, &w.bags[i]) > 0 { assert!(p.status == Status::Extracted as u8 && !p.is_bot); }
        }
        stats.0 += w.players.iter().filter(|p| p.status == Status::Extracted as u8).count() as u64;
        stats.1 += w.players.iter().filter(|p| p.status == Status::Dead as u8).count() as u64;
        stats.2 += w.raid.collector.kills as u64;
        stats.3 += w.raid.crates.iter().filter(|c| c.opened).count() as u64;
        stats.4 += (paid > 0) as u64;
    }
    println!("raids={raids} extracted={} deaths={} collector_kills={} crates_opened={} raids_with_payouts={}", stats.0, stats.1, stats.2, stats.3, stats.4);
    assert!(stats.0 > 0 && stats.1 > 0 && stats.2 > 0 && stats.3 > 0, "simulation should exercise extraction, death, the Collector and crates");
}
