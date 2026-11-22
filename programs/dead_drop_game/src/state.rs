//! Accounts and the tunable rule set. Every tunable number lives in `Rules` (stored in `Config`,
//! snapshotted into each `Raid` at creation so a running raid never changes rules mid-way).
use anchor_lang::prelude::*;

pub const MAX_PLAYERS: usize = 8;
pub const MAX_CRATES: usize = 10; // ceil(8 * 1.25)
pub const BAG_SLOTS: usize = 6;
pub const POUCH_SLOTS: usize = 12;
pub const EXIT_COUNT: usize = 3;
pub const HIST: usize = 8;
pub const PATH_SAMPLES: usize = 125; // one sample every 2 s
pub const NONE: u8 = 255;

pub const CONFIG_SEED: &[u8] = b"config";
pub const RAID_SEED: &[u8] = b"raid";
pub const LOG_SEED: &[u8] = b"raid_log";
pub const SECRET_SEED: &[u8] = b"raid_secret";
pub const PLAYER_SEED: &[u8] = b"player";
pub const BAG_SEED: &[u8] = b"bag";
pub const POUCH_SEED: &[u8] = b"pouch";
pub const VAULT_AUTH_SEED: &[u8] = b"vault_authority";

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct WeaponStats {
    pub damage: u8,
    pub pellets: u8,
    pub cooldown_ticks: u8,
    pub range_cm: u16,
    pub magazine: u8,
    pub reload_ticks: u8,
    /// Extra hit width per metre of distance (cm per m), models pellet spread.
    pub spread_cm_per_m: u16,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct Rules {
    // Lobby (seconds, Solana clock)
    pub min_players: u8,
    pub max_players: u8,
    pub lobby_wait_s: u16,
    pub bot_fill_s: u16,
    pub lobby_cancel_s: u16,
    // Clock (ticks are 20 Hz by default)
    pub tick_ms: u16,
    pub slot_ms: u16,
    pub min_tick_slots: u8,
    pub storm_first_tick: u16,
    pub storm_interval_ticks: u16,
    pub storm_warn_ticks: u16,
    pub collector_wake_tick: u16,
    pub exits_open_tick: u16,
    pub raid_end_tick: u16,
    // Player
    pub health: u8,
    pub armour_max: u8,
    pub armour_plate: u8,
    pub walk_cm_s: u16,
    pub sprint_cm_s: u16,
    pub move_bank_ticks: u8,
    pub crate_open_ticks: u8,
    pub extract_ticks: u8,
    pub interact_cm: u16,
    pub exit_radius_cm: u16,
    pub noise_cm: u16,
    pub noise_memory_ticks: u8,
    pub medkit_hp: u8,
    pub medkit_ticks: u8,
    pub flash_cm: u16,
    pub flash_blind_ticks: u8,
    // Weapons: [pistol, shotgun, rifle]
    pub weapons: [WeaponStats; 3],
    // Combat
    pub hit_radius_cm: u16,
    pub hit_tolerance_cm: u16,
    pub max_input_lag_ticks: u8,
    pub max_input_lead_ticks: u8,
    pub max_fire_lag_ticks: u8,
    // Storm
    pub storm_shrink_pct: u8,
    pub storm_dps: u8,
    pub storm_dps_step: u8,
    // Collector
    pub collector_enabled: bool,
    pub collector_cm_s: u16,
    pub collector_step_pct: u8,
    pub collector_retarget_ticks: u8,
    pub collector_switch_pct: u8,
    pub collector_lock_cm: u16,
    pub collector_lock_ticks: u8,
    pub collector_lunge_cm_s: u16,
    pub collector_lunge_ticks: u8,
    pub collector_catch_cm: u16,
    pub collector_stun_ticks: u8,
    pub collector_stun_immune_ticks: u8,
    pub collector_door_ticks: u8,
    // Loot
    pub crates_per_player_pct: u16,
    pub tier_share_bps: [u16; 5],
    pub tier_mult_x10: [u16; 5],
    /// Chance (percent) that a crate also holds [flashbang, armour plate, medkit, shotgun, rifle].
    pub extra_chance_pct: [u8; 5],
    /// Test tokens pulled from the vault reserve into each Free Play pool (0 = points only).
    pub free_play_pool: u64,
    /// Points value of one x10 multiplier when a raid has no token pool.
    pub points_per_mult: u64,
}

impl Rules {
    /// PRD "Raid rules" starting values. 20 Hz tick, 1 tile = 100 cm.
    pub fn prd_defaults() -> Self {
        Rules {
            min_players: 2,
            max_players: 8,
            lobby_wait_s: 30,
            bot_fill_s: 15,
            lobby_cancel_s: 120,
            tick_ms: 50,
            slot_ms: 10,
            min_tick_slots: 4,
            storm_first_tick: 900,      // 0:45
            storm_interval_ticks: 900,  // every 45 s
            storm_warn_ticks: 200,      // next circle shown 10 s before
            collector_wake_tick: 1200,  // 1:00
            exits_open_tick: 1800,      // 1:30
            raid_end_tick: 4800,        // 4:00
            health: 100,
            armour_max: 50,
            armour_plate: 25,
            walk_cm_s: 400,
            sprint_cm_s: 600,
            move_bank_ticks: 6,
            crate_open_ticks: 40,       // 2 s
            extract_ticks: 100,         // 5 s
            interact_cm: 150,
            exit_radius_cm: 150,
            noise_cm: 2000,             // sprint noise 20 m
            noise_memory_ticks: 20,
            medkit_hp: 40,
            medkit_ticks: 60,           // over 3 s
            flash_cm: 600,
            flash_blind_ticks: 40,
            weapons: [
                // pistol: 20 dmg, 3/s, 12 m, mag 12, 1.2 s reload
                WeaponStats { damage: 20, pellets: 1, cooldown_ticks: 7, range_cm: 1200, magazine: 12, reload_ticks: 24, spread_cm_per_m: 0 },
                // shotgun: 8 x 9 pellets, 1/s, 6 m, mag 4, 2.5 s reload
                WeaponStats { damage: 8, pellets: 9, cooldown_ticks: 20, range_cm: 600, magazine: 4, reload_ticks: 50, spread_cm_per_m: 18 },
                // rifle: 15 dmg, 8/s, 18 m, mag 24, 2 s reload (crates only; not in R0 loot table)
                WeaponStats { damage: 15, pellets: 1, cooldown_ticks: 3, range_cm: 1800, magazine: 24, reload_ticks: 40, spread_cm_per_m: 0 },
            ],
            hit_radius_cm: 45,
            hit_tolerance_cm: 60,
            max_input_lag_ticks: 10,
            max_input_lead_ticks: 2,
            max_fire_lag_ticks: 6,
            storm_shrink_pct: 25,
            storm_dps: 5,
            storm_dps_step: 5,
            collector_enabled: true,
            collector_cm_s: 450,
            collector_step_pct: 5,
            collector_retarget_ticks: 60, // 3 s
            collector_switch_pct: 10,
            collector_lock_cm: 800,
            collector_lock_ticks: 40,     // 2 s warning
            collector_lunge_cm_s: 900,
            collector_lunge_ticks: 15,
            collector_catch_cm: 100,
            collector_stun_ticks: 60,     // 3 s
            collector_stun_immune_ticks: 120, // 6 s
            collector_door_ticks: 30,     // 1.5 s
            crates_per_player_pct: 125,
            tier_share_bps: [5500, 2700, 1200, 500, 100],
            tier_mult_x10: [2, 5, 15, 40, 150],
            extra_chance_pct: [16, 20, 20, 20, 0],
            free_play_pool: 100_000_000, // 100 test tokens (6 decimals) per Free Play raid, from the vault reserve
            points_per_mult: 10,
        }
    }
}

#[account]
#[derive(InitSpace)]
pub struct Config {
    pub admin: Pubkey,
    pub paused: bool,
    pub version: u16,
    /// The Private Ephemeral Rollup (TEE) validator every raid is delegated to.
    pub tee_validator: Pubkey,
    pub rules: Rules,
    pub raids_created: u64,
    pub bump: u8,
}

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Mode { FreePlay = 0, Private = 1, Paid = 2 }

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum RaidState { Lobby = 0, Locking = 1, Ready = 2, Live = 3, Ended = 4, Settled = 5, Cancelled = 6 }

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Status { Alive = 0, Dead = 1, Extracted = 2 }

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Cause { None = 0, Shot = 1, Storm = 2, Collector = 3 }

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum ItemKind { Empty = 0, Loot = 1, Flashbang = 2, Armour = 3, Medkit = 4 }

#[repr(u8)]
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum CState { Asleep = 0, Hunt = 1, LockOn = 2, Lunge = 3, Stunned = 4, Idle = 5 }

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct Item {
    pub kind: u8,
    pub tier: u8,
    pub value: u64,
}
impl Item {
    pub fn is_empty(&self) -> bool { self.kind == ItemKind::Empty as u8 }
    pub fn loot_value(&self) -> u64 { if self.kind == ItemKind::Loot as u8 { self.value } else { 0 } }
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct CrateSlot {
    pub spawn: u8,
    pub opened: bool,
    pub opened_by: u8,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct Storm {
    pub cx: i32,
    pub cy: i32,
    pub r: i32,
    pub ncx: i32,
    pub ncy: i32,
    pub nr: i32,
    pub shrinks: u8,
    pub next_shrink_tick: u32,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct Collector {
    pub state: u8,
    pub x: i32,
    pub y: i32,
    pub target: u8,
    pub last_retarget: u32,
    pub lock_start: u32,
    pub lunge_until: u32,
    pub stun_until: u32,
    pub immune_until: u32,
    pub door: u8,
    pub door_until: u32,
    pub kills: u8,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct PouchPos {
    pub x: i32,
    pub y: i32,
    pub nonempty: bool,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct Flash {
    pub x: i32,
    pub y: i32,
    pub tick: u32,
    pub by: u8,
    pub stunned: bool,
}

/// Public raid state. Lives on Solana in the lobby, then on the Private ER (TEE) during the raid.
#[account]
#[derive(InitSpace, Default)]
pub struct Raid {
    pub raid_id: u64,
    pub host: Pubkey,
    pub mode: u8,
    pub state: u8,
    pub level: u8,
    pub entry_fee: u64,
    pub created_ts: i64,
    pub min_reached_ts: i64,
    pub locked_ts: i64,
    pub rules: Rules,
    pub player_count: u8,
    pub players: [Pubkey; MAX_PLAYERS],
    pub bot_mask: u8,
    /// Public VRF seed from lock (spawns, crate spots, exits, storm centres, loot item list).
    pub seed: [u8; 32],
    pub seed_ready: bool,
    /// Set by the private VRF callback (crate contents) inside the TEE.
    pub loot_ready: bool,
    pub delegated_mask: u8,
    pub privacy_mask: u8,
    pub undelegated_mask: u8,
    pub settled_mask: u8,
    /// Total loot value in the pool (tokens), or points if `points_mode`.
    pub pool_total: u64,
    pub points_mode: bool,
    pub crate_count: u8,
    pub crates: [CrateSlot; MAX_CRATES],
    /// Public item list (fixed at lock). Which crate holds which item is private (RaidSecret).
    pub loot_values: [u64; MAX_CRATES],
    pub loot_tiers: [u8; MAX_CRATES],
    pub exits: [u8; EXIT_COUNT],
    pub spawn_of: [u8; MAX_PLAYERS],
    pub tick: u32,
    pub last_tick_slot: u64,
    pub storm: Storm,
    pub collector: Collector,
    pub doors: [u8; 10],
    pub flash: Flash,
    /// Public positions of dropped-item pouches (contents are private). Pouch i belongs to player i / 2.
    pub pouches: [PouchPos; 2 * MAX_PLAYERS],
    pub alive_mask: u8,
    pub extracted_mask: u8,
    pub ended_tick: u32,
    pub total_paid: u64,
    pub total_rolled_over: u64,
    pub bump: u8,
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct Kill {
    pub tick: u32,
    pub killer: u8, // player index, or NONE for storm / Collector
    pub victim: u8,
    pub cause: u8,
    pub weapon: u8,
    pub bag_dropped: bool,
}

/// Public raid record: kill log and Collector path (sampled once per second).
#[account]
#[derive(InitSpace)]
pub struct RaidLog {
    pub raid: Pubkey,
    pub kill_count: u8,
    pub kills: [Kill; MAX_PLAYERS],
    pub path_len: u16,
    /// Packed (x_dm << 16) | y_dm, decimetres.
    pub path: [u32; PATH_SAMPLES],
}

/// Private: crate contents. No permission members during the raid; public after end_raid commits it.
#[account]
#[derive(InitSpace, Default)]
pub struct RaidSecret {
    pub raid: Pubkey,
    pub seed: [u8; 32],
    pub ready: bool,
    /// crate i holds loot item `crate_item[i]` from Raid.loot_values.
    pub crate_item: [u8; MAX_CRATES],
    /// crate i extra item: 0 none, else ItemKind (2..4) or 10 + weapon kind.
    pub crate_extra: [u8; MAX_CRATES],
}

#[derive(AnchorSerialize, AnchorDeserialize, Clone, Copy, Debug, Default, PartialEq, InitSpace)]
pub struct PosSample {
    pub tick: u32,
    pub x: i32,
    pub y: i32,
}

/// Public per-player state (positions are game coordinates, never real-world).
#[account]
#[derive(InitSpace, Default)]
pub struct PlayerState {
    pub raid: Pubkey,
    pub owner: Pubkey,
    pub index: u8,
    pub is_bot: bool,
    pub status: u8,
    pub x: i32,
    pub y: i32,
    pub aim_x: i16,
    pub aim_y: i16,
    pub hp: u8,
    pub armour: u8,
    pub weapons: [u8; 2],
    pub active: u8,
    pub ammo: [u8; 2],
    pub reloading: bool,
    pub reload_until: u32,
    pub next_fire: u32,
    pub last_counter: u64,
    pub last_input_tick: u32,
    pub move_bank: u8,
    pub sprinting: bool,
    pub last_noise_tick: u32,
    pub last_damage_tick: u32,
    pub last_hit_by: u8,
    pub death_tick: u32,
    pub death_cause: u8,
    pub opening: u8,
    pub open_start: u32,
    pub extract_exit: u8,
    pub extract_start: u32,
    pub heal_left: u8,
    pub heal_until: u32,
    pub blinded_until: u32,
    pub dropped_tick: u32,
    /// Session key registered at join: also allowed to read the private bag (no second wallet prompt).
    pub session: Pubkey,
    /// Public: "carries something" icon. Never the value.
    pub bag_nonempty: bool,
    pub hist: [PosSample; HIST],
    pub hist_head: u8,
    pub kills: u8,
    pub crates_opened: u8,
    pub collector_escapes: u8,
    pub settled: bool,
    pub payout: u64,
    pub bump: u8,
}

/// Private: owner-only during the raid.
#[account]
#[derive(InitSpace, Default)]
pub struct Bag {
    pub raid: Pubkey,
    pub owner: Pubkey,
    pub items: [Item; BAG_SLOTS],
    pub bump: u8,
}
impl Bag {
    pub fn value(&self) -> u64 { self.items.iter().map(|i| i.loot_value()).sum() }
}

/// Private, no members: items a player dropped on purpose. Contents hidden until picked up.
#[account]
#[derive(InitSpace, Default)]
pub struct Pouch {
    pub raid: Pubkey,
    pub index: u8,
    pub items: [Item; POUCH_SLOTS],
    pub bump: u8,
}
impl Pouch {
    pub fn value(&self) -> u64 { self.items.iter().map(|i| i.loot_value()).sum() }
}
