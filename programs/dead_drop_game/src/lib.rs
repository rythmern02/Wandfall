//! dead_drop_game: raids for Dead Drop, an extraction battle royale on MagicBlock.
//!
//! Lifecycle (see docs/architecture.md):
//!   Solana:      init_config -> create_raid -> join_raid* -> lock_raid (VRF) -> on_lock_vrf
//!                -> delegate_player* -> delegate_raid            (all raid accounts -> Private ER)
//!   Private ER:  setup_privacy* + setup_secret_privacy -> request_loot (VRF) -> on_loot_vrf
//!                -> start_raid -> schedule_tick (crank, 20 Hz) -> inputs / fire / crates / extract ...
//!                -> end_raid_player* -> end_raid                 (commit + undelegate)
//!   Solana:      settle_player* -> finalize_raid                 (payouts + rollover, via vault)
//! Money accounts (vault, pots, rollover) are never delegated.
use anchor_lang::prelude::*;
use anchor_lang::solana_program::instruction::{AccountMeta, Instruction};
use ephemeral_rollups_sdk::access_control::{
    instructions::{CloseEphemeralPermissionCpi, CreateEphemeralPermissionCpi},
    structs::{EphemeralMembersArgs, EphemeralPermission, Member, TX_BALANCES_FLAG, TX_LOGS_FLAG, TX_MESSAGE_FLAG},
};
use ephemeral_rollups_sdk::anchor::{ephemeral, vrf};
use dead_drop_vault::program::DeadDropVault;
use ephemeral_rollups_sdk::consts::MAGIC_PROGRAM_ID;
use ephemeral_rollups_sdk::cpi::DelegateConfig;
use ephemeral_rollups_sdk::ephem::MagicIntentBundleBuilder;
use ephemeral_rollups_sdk::vrf::consts::program_identity_pubkey;
use ephemeral_rollups_sdk::vrf::instructions::{create_request_randomness_ix_const, RequestRandomnessParams};
use ephemeral_rollups_sdk::vrf::types::SerializableAccountMeta;
use magicblock_magic_program_api::{args::ScheduleTaskArgs, instruction::MagicBlockInstruction};
use session_keys::{session_auth_or, SessionError};

pub mod contexts;
pub mod errors;
pub mod geom;
pub mod map_data;
pub mod sim;
pub mod state;

use contexts::*;
use errors::GameError;
use state::*;

declare_id!("EjcVLx5o2pDQVEmjhXnZoGvgsXTJcQcsntXy8KQmHCPi");

const PROGRAM_IDENTITY: Pubkey = program_identity_pubkey(&crate::ID);
pub const VERSION: u16 = 1;

fn perm_rent() -> u64 { ephemeral_rollups_sdk::ephemeral_accounts::rent(EphemeralPermission::size_of(2) as u32) }

fn fund_rent<'info>(from: &Signer<'info>, to: &AccountInfo<'info>, sys: &Program<'info, System>) -> Result<()> {
    anchor_lang::system_program::transfer(
        CpiContext::new(sys.key(), anchor_lang::system_program::Transfer { from: from.to_account_info(), to: to.clone() }),
        perm_rent(),
    )
}

fn vault_signer<'a>(bump: &'a [u8; 1]) -> [&'a [u8]; 2] { [VAULT_AUTH_SEED, bump] }

#[ephemeral]
#[program]
pub mod dead_drop_game {
    use super::*;

    // ============================================================ config

    /// Creates the config with the PRD's starting values (Rules::prd_defaults). Tune with update_config.
    pub fn init_config(ctx: Context<InitConfig>, tee_validator: Pubkey) -> Result<()> {
        let c = &mut ctx.accounts.config;
        c.admin = ctx.accounts.admin.key();
        c.version = VERSION;
        c.tee_validator = tee_validator;
        c.rules = Rules::prd_defaults();
        c.bump = ctx.bumps.config;
        Ok(())
    }

    pub fn update_config(ctx: Context<UpdateConfig>, rules: Rules, tee_validator: Pubkey, paused: bool) -> Result<()> {
        let c = &mut ctx.accounts.config;
        c.rules = rules;
        c.tee_validator = tee_validator;
        c.paused = paused;
        c.version = VERSION;
        Ok(())
    }

    // ============================================================ lobby (Solana)

    /// Opens a lobby. `raid_id` must be the next id (config.raids_created) so lobbies are discoverable.
    pub fn create_raid(ctx: Context<CreateRaid>, raid_id: u64, mode: u8, entry_fee: u64, max_players: u8, collector_enabled: bool, storm_speed_pct: u16) -> Result<()> {
        let config = &mut ctx.accounts.config;
        require!(!config.paused, GameError::Paused);
        require!(raid_id == config.raids_created, GameError::BadIndex);
        require!(mode <= Mode::Private as u8, GameError::PaidDisabled); // real-loot raids are R3
        require!(mode != Mode::FreePlay as u8 || entry_fee == 0, GameError::FreePlayNoFee);
        require!(max_players >= 2 && max_players as usize <= MAX_PLAYERS, GameError::BadSettings);
        require!((25..=400).contains(&storm_speed_pct), GameError::BadSettings);
        config.raids_created += 1;
        let mut rules = config.rules;
        rules.max_players = max_players;
        if mode == Mode::Private as u8 { rules.collector_enabled = collector_enabled; }
        // Host storm speed: >100 = faster shrinks.
        rules.storm_first_tick = (rules.storm_first_tick as u32 * 100 / storm_speed_pct as u32) as u16;
        rules.storm_interval_ticks = (rules.storm_interval_ticks as u32 * 100 / storm_speed_pct as u32).max(100) as u16;

        let raid_key = ctx.accounts.raid.key();
        let raid = &mut ctx.accounts.raid;
        raid.raid_id = raid_id;
        raid.host = ctx.accounts.host.key();
        raid.mode = mode;
        raid.state = RaidState::Lobby as u8;
        raid.level = if entry_fee == 0 { 0 } else { 1 };
        raid.entry_fee = entry_fee;
        raid.created_ts = Clock::get()?.unix_timestamp;
        raid.rules = rules;
        raid.spawn_of = [NONE; MAX_PLAYERS];
        raid.bump = ctx.bumps.raid;
        ctx.accounts.raid_log.raid = raid_key;
        ctx.accounts.secret.raid = raid_key;
        fund_rent(&ctx.accounts.host, &ctx.accounts.secret.to_account_info(), &ctx.accounts.system_program)?;

        let bump = [ctx.bumps.vault_authority];
        let seeds = vault_signer(&bump);
        dead_drop_vault::cpi::open_pot(
            CpiContext::new_with_signer(ctx.accounts.vault_program.key(), dead_drop_vault::cpi::accounts::OpenPot {
                payer: ctx.accounts.host.to_account_info(),
                game_authority: ctx.accounts.vault_authority.to_account_info(),
                state: ctx.accounts.vault_state.to_account_info(),
                pot: ctx.accounts.pot.to_account_info(),
                rollover: ctx.accounts.rollover.to_account_info(),
                system_program: ctx.accounts.system_program.to_account_info(),
            }, &[&seeds]),
            raid_key, raid.level,
        )?;
        emit!(RaidCreated { raid: raid_key, raid_id, mode, entry_fee, host: raid.host });
        Ok(())
    }

    /// Joins a lobby: creates PlayerState, Bag and two Pouches, pays the entry into escrow.
    /// The client puts this in the same transaction as the session-key creation, so a raid
    /// needs exactly one wallet approval.
    pub fn join_raid(ctx: Context<JoinRaid>, is_bot: bool, session: Pubkey) -> Result<()> {
        require!(!ctx.accounts.config.paused, GameError::Paused);
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Lobby as u8, GameError::BadState);
        require!((raid.player_count as usize) < raid.rules.max_players as usize, GameError::LobbyFull);
        require!(!is_bot || raid.mode == Mode::FreePlay as u8, GameError::BotsFreePlayOnly);
        let owner = ctx.accounts.owner.key();
        require!(!raid.players[..raid.player_count as usize].contains(&owner), GameError::AlreadyJoined);
        let i = raid.player_count as usize;
        raid.players[i] = owner;
        if is_bot { raid.bot_mask |= 1 << i; }
        raid.player_count += 1;
        if raid.player_count >= raid.rules.min_players && raid.min_reached_ts == 0 { raid.min_reached_ts = Clock::get()?.unix_timestamp; }
        let raid_key = raid.key();
        let p = &mut ctx.accounts.player;
        p.raid = raid_key;
        p.owner = owner;
        p.index = NONE;
        p.is_bot = is_bot;
        p.session = session;
        p.bump = ctx.bumps.player;
        let b = &mut ctx.accounts.bag;
        b.raid = raid_key; b.owner = owner; b.bump = ctx.bumps.bag;
        ctx.accounts.pouch0.raid = raid_key; ctx.accounts.pouch0.index = 0; ctx.accounts.pouch0.bump = ctx.bumps.pouch0;
        ctx.accounts.pouch1.raid = raid_key; ctx.accounts.pouch1.index = 1; ctx.accounts.pouch1.bump = ctx.bumps.pouch1;
        // Pre-fund rent for the ephemeral permissions created on the rollup (the PDAs pay there).
        let sys = &ctx.accounts.system_program;
        fund_rent(&ctx.accounts.owner, &ctx.accounts.bag.to_account_info(), sys)?;
        fund_rent(&ctx.accounts.owner, &ctx.accounts.pouch0.to_account_info(), sys)?;
        fund_rent(&ctx.accounts.owner, &ctx.accounts.pouch1.to_account_info(), sys)?;
        let fee = ctx.accounts.raid.entry_fee;
        if fee > 0 {
            let a = &ctx.accounts;
            let (Some(va), Some(vs), Some(pot), Some(ata), Some(vt), Some(tp), Some(vp)) = (&a.vault_authority, &a.vault_state, &a.pot, &a.owner_ata, &a.vault_tokens, &a.token_program, &a.vault_program) else {
                return err!(GameError::AccountMismatch);
            };
            let bump = [ctx.bumps.vault_authority.ok_or(GameError::AccountMismatch)?];
            let seeds = vault_signer(&bump);
            dead_drop_vault::cpi::deposit_entry(
                CpiContext::new_with_signer(vp.key(), dead_drop_vault::cpi::accounts::DepositEntry {
                    player: a.owner.to_account_info(), game_authority: va.to_account_info(), state: vs.to_account_info(),
                    pot: pot.to_account_info(), player_ata: ata.to_account_info(), vault_tokens: vt.to_account_info(), token_program: tp.to_account_info(),
                }, &[&seeds]),
                fee,
            )?;
        }
        emit!(PlayerJoined { raid: raid_key, owner, is_bot });
        Ok(())
    }

    /// Leave before lock (or after a cancel): entry refunded, accounts closed.
    pub fn leave_lobby(ctx: Context<LeaveLobby>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Lobby as u8 || raid.state == RaidState::Cancelled as u8, GameError::BadState);
        let owner = ctx.accounts.owner.key();
        let n = raid.player_count as usize;
        let i = raid.players[..n].iter().position(|k| *k == owner).ok_or(GameError::AccountMismatch)?;
        let was_bot = raid.bot_mask & (1 << i) != 0;
        // Compact the list (indices are only assigned at start).
        for j in i..n - 1 {
            raid.players[j] = raid.players[j + 1];
            let bit_next = (raid.bot_mask >> (j + 1)) & 1;
            raid.bot_mask = (raid.bot_mask & !(1 << j)) | (bit_next << j);
        }
        raid.players[n - 1] = Pubkey::default();
        raid.bot_mask &= !(1 << (n - 1));
        raid.player_count -= 1;
        if raid.player_count < raid.rules.min_players { raid.min_reached_ts = 0; }
        let _ = was_bot;
        let fee = raid.entry_fee;
        if fee > 0 {
            let a = &ctx.accounts;
            let (Some(va), Some(vs), Some(pot), Some(ata), Some(vt), Some(tp), Some(vp)) = (&a.vault_authority, &a.vault_state, &a.pot, &a.owner_ata, &a.vault_tokens, &a.token_program, &a.vault_program) else {
                return err!(GameError::AccountMismatch);
            };
            require!(ata.owner == owner, GameError::AccountMismatch);
            let bump = [ctx.bumps.vault_authority.ok_or(GameError::AccountMismatch)?];
            let seeds = vault_signer(&bump);
            dead_drop_vault::cpi::refund_entry(
                CpiContext::new_with_signer(vp.key(), dead_drop_vault::cpi::accounts::PayFromVault {
                    game_authority: va.to_account_info(), state: vs.to_account_info(), pot: pot.to_account_info(),
                    to_ata: ata.to_account_info(), vault_tokens: vt.to_account_info(), token_program: tp.to_account_info(),
                }, &[&seeds]),
                fee,
            )?;
        }
        Ok(())
    }

    /// Anyone may cancel a lobby that never filled in time; players then leave for refunds.
    pub fn cancel_raid(ctx: Context<RaidOnly>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Lobby as u8, GameError::BadState);
        let now = Clock::get()?.unix_timestamp;
        require!(raid.player_count < raid.rules.min_players && now >= raid.created_ts + raid.rules.lobby_cancel_s as i64, GameError::CannotLock);
        raid.state = RaidState::Cancelled as u8;
        Ok(())
    }

    /// Locks the lobby: fixes the loot pool (vault) and requests the public VRF seed.
    /// Anyone can call it once the lobby is full, or 30 s after the minimum player count joined.
    pub fn lock_raid(ctx: Context<LockRaid>, client_seed: u8) -> Result<()> {
        let now = Clock::get()?.unix_timestamp;
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Lobby as u8, GameError::BadState);
        let full = raid.player_count >= raid.rules.max_players;
        let waited = raid.player_count >= raid.rules.min_players && raid.min_reached_ts > 0 && now >= raid.min_reached_ts + raid.rules.lobby_wait_s as i64;
        require!(full || waited, GameError::CannotLock);
        raid.state = RaidState::Locking as u8;
        raid.locked_ts = now;
        let free_play = if raid.mode == Mode::FreePlay as u8 { raid.rules.free_play_pool } else { 0 };
        let bump = [ctx.bumps.vault_authority];
        let seeds = vault_signer(&bump);
        dead_drop_vault::cpi::lock_pot(
            CpiContext::new_with_signer(ctx.accounts.vault_program.key(), dead_drop_vault::cpi::accounts::LockPot {
                game_authority: ctx.accounts.vault_authority.to_account_info(),
                state: ctx.accounts.vault_state.to_account_info(),
                pot: ctx.accounts.pot.to_account_info(),
                rollover: ctx.accounts.rollover.to_account_info(),
            }, &[&seeds]),
            free_play,
        )?;
        // Read the fixed pool back from the vault's pot account.
        let pot_data = ctx.accounts.pot.try_borrow_data()?;
        let pot = dead_drop_vault::RaidPot::try_deserialize(&mut &pot_data[..])?;
        require!(pot.raid == raid.key(), GameError::AccountMismatch);
        raid.pool_total = pot.pool;
        drop(pot_data);

        let ix = create_request_randomness_ix_const(RequestRandomnessParams {
            payer: ctx.accounts.payer.key(),
            oracle_queue: ctx.accounts.oracle_queue.key(),
            callback_program_id: crate::ID,
            callback_discriminator: instruction::OnLockVrf::DISCRIMINATOR.to_vec(),
            caller_seed: [client_seed; 32],
            accounts_metas: Some(vec![SerializableAccountMeta { pubkey: raid.key(), is_signer: false, is_writable: true }]),
            ..Default::default()
        }, PROGRAM_IDENTITY);
        ctx.accounts.invoke_signed_vrf(&ctx.accounts.payer.to_account_info(), &ix)?;
        Ok(())
    }

    /// Public VRF callback (Solana): spawns, crate spots, exits, storm centres, loot item list.
    pub fn on_lock_vrf(ctx: Context<VrfRaidCallback>, randomness: [u8; 32]) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Locking as u8 && !raid.seed_ready, GameError::BadState);
        sim::on_lock_seed(raid, randomness);
        raid.state = RaidState::Ready as u8;
        emit!(RaidLocked { raid: raid.key(), seed: randomness, pool_total: raid.pool_total, crates: raid.crate_count });
        Ok(())
    }

    // ============================================================ delegation (Solana -> Private ER)

    pub fn delegate_player(ctx: Context<DelegatePlayer>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Ready as u8, GameError::BadState);
        require!(ctx.accounts.validator.key() == ctx.accounts.config.tee_validator, GameError::WrongValidator);
        let owner = ctx.accounts.owner.key();
        let i = raid.players[..raid.player_count as usize].iter().position(|k| *k == owner).ok_or(GameError::AccountMismatch)?;
        raid.delegated_mask |= 1 << i;
        let rk = raid.key();
        let cfg = || DelegateConfig { validator: Some(ctx.accounts.config.tee_validator), ..Default::default() };
        ctx.accounts.delegate_player(&ctx.accounts.payer, &[PLAYER_SEED, rk.as_ref(), owner.as_ref()], cfg())?;
        ctx.accounts.delegate_bag(&ctx.accounts.payer, &[BAG_SEED, rk.as_ref(), owner.as_ref()], cfg())?;
        ctx.accounts.delegate_pouch0(&ctx.accounts.payer, &[POUCH_SEED, rk.as_ref(), owner.as_ref(), &[0]], cfg())?;
        ctx.accounts.delegate_pouch1(&ctx.accounts.payer, &[POUCH_SEED, rk.as_ref(), owner.as_ref(), &[1]], cfg())?;
        Ok(())
    }

    /// Last delegation step: Raid, RaidLog and RaidSecret move to the Private ER.
    pub fn delegate_raid(ctx: Context<DelegateRaid>) -> Result<()> {
        require!(ctx.accounts.validator.key() == ctx.accounts.config.tee_validator, GameError::WrongValidator);
        let (raid_id, ok) = {
            let data = ctx.accounts.raid.try_borrow_data()?;
            let raid = Raid::try_deserialize(&mut &data[..])?;
            let all = ((1u16 << raid.player_count) - 1) as u8;
            (raid.raid_id, raid.state == RaidState::Ready as u8 && raid.delegated_mask == all)
        };
        require!(ok, GameError::BadState);
        let (pda, _) = Pubkey::find_program_address(&[RAID_SEED, &raid_id.to_le_bytes()], &crate::ID);
        require_keys_eq!(pda, ctx.accounts.raid.key(), GameError::AccountMismatch);
        let rk = ctx.accounts.raid.key();
        let cfg = || DelegateConfig { validator: Some(ctx.accounts.config.tee_validator), ..Default::default() };
        ctx.accounts.delegate_raid_log(&ctx.accounts.payer, &[LOG_SEED, rk.as_ref()], cfg())?;
        ctx.accounts.delegate_secret(&ctx.accounts.payer, &[SECRET_SEED, rk.as_ref()], cfg())?;
        ctx.accounts.delegate_raid(&ctx.accounts.payer, &[RAID_SEED, &raid_id.to_le_bytes()], cfg())?;
        Ok(())
    }

    // ============================================================ private setup (Private ER)

    /// Bag: readable only by its owner. Pouches: readable by nobody until picked up.
    pub fn setup_privacy<'info>(ctx: Context<'info, SetupPrivacy<'info>>) -> Result<()> {
        let a = &ctx.accounts;
        let rk = a.raid.key();
        let owner = a.player.owner;
        let mk = |acc: AccountInfo<'info>, perm: AccountInfo<'info>, members: Vec<Member>, seeds: &[&[u8]]| -> Result<()> {
            if perm.lamports() > 0 { return Ok(()); }
            CreateEphemeralPermissionCpi {
                payer: acc.clone(), permissioned_account: acc, permission: perm,
                vault: a.ephemeral_vault.to_account_info(), magic_program: a.magic_program.to_account_info(),
                permission_program: a.permission_program.to_account_info(),
                args: EphemeralMembersArgs { is_private: true, members },
            }.invoke_signed(&[seeds])?;
            Ok(())
        };
        let flags = TX_LOGS_FLAG | TX_MESSAGE_FLAG | TX_BALANCES_FLAG;
        mk(a.bag.to_account_info(), a.bag_permission.to_account_info(), {
            let mut m = vec![Member { flags, pubkey: owner }];
            if a.player.session != Pubkey::default() && a.player.session != owner { m.push(Member { flags, pubkey: a.player.session }); }
            m
        }, &[BAG_SEED, rk.as_ref(), owner.as_ref(), &[a.bag.bump]])?;
        mk(a.pouch0.to_account_info(), a.pouch0_permission.to_account_info(), vec![], &[POUCH_SEED, rk.as_ref(), owner.as_ref(), &[0], &[a.pouch0.bump]])?;
        mk(a.pouch1.to_account_info(), a.pouch1_permission.to_account_info(), vec![], &[POUCH_SEED, rk.as_ref(), owner.as_ref(), &[1], &[a.pouch1.bump]])?;
        let i = ctx.accounts.raid.players[..ctx.accounts.raid.player_count as usize].iter().position(|k| *k == owner).ok_or(GameError::AccountMismatch)?;
        ctx.accounts.raid.privacy_mask |= 1 << i;
        Ok(())
    }

    pub fn setup_secret_privacy(ctx: Context<SetupSecretPrivacy>) -> Result<()> {
        let a = &ctx.accounts;
        if a.permission.lamports() > 0 { return Ok(()); }
        let rk = a.raid.key();
        let bump = [ctx.bumps.secret];
        CreateEphemeralPermissionCpi {
            payer: a.secret.to_account_info(), permissioned_account: a.secret.to_account_info(), permission: a.permission.to_account_info(),
            vault: a.ephemeral_vault.to_account_info(), magic_program: a.magic_program.to_account_info(),
            permission_program: a.permission_program.to_account_info(),
            args: EphemeralMembersArgs { is_private: true, members: vec![] },
        }.invoke_signed(&[&[SECRET_SEED, rk.as_ref(), &bump]])?;
        Ok(())
    }

    /// Private VRF, requested inside the TEE: decides which item is in which crate.
    pub fn request_loot(ctx: Context<RequestLoot>, client_seed: u8) -> Result<()> {
        require!(ctx.accounts.raid.state == RaidState::Ready as u8 && !ctx.accounts.raid.loot_ready, GameError::BadState);
        let ix = create_request_randomness_ix_const(RequestRandomnessParams {
            payer: ctx.accounts.payer.key(),
            oracle_queue: ctx.accounts.oracle_queue.key(),
            callback_program_id: crate::ID,
            callback_discriminator: instruction::OnLootVrf::DISCRIMINATOR.to_vec(),
            caller_seed: [client_seed; 32],
            accounts_metas: Some(vec![
                SerializableAccountMeta { pubkey: ctx.accounts.raid.key(), is_signer: false, is_writable: true },
                SerializableAccountMeta { pubkey: ctx.accounts.secret.key(), is_signer: false, is_writable: true },
            ]),
            ..Default::default()
        }, PROGRAM_IDENTITY);
        ctx.accounts.invoke_signed_vrf(&ctx.accounts.payer.to_account_info(), &ix)?;
        Ok(())
    }

    pub fn on_loot_vrf(ctx: Context<VrfLootCallback>, randomness: [u8; 32]) -> Result<()> {
        require!(!ctx.accounts.raid.loot_ready, GameError::BadState);
        sim::on_loot_seed(&ctx.accounts.raid, &mut ctx.accounts.secret, randomness);
        ctx.accounts.raid.loot_ready = true;
        Ok(())
    }

    /// Drop. Remaining accounts: every PlayerState, in raid order (writable).
    pub fn start_raid<'info>(ctx: Context<'info, RaidOnly<'info>>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        let n = raid.player_count as usize;
        let all = ((1u16 << n) - 1) as u8;
        require!(raid.state == RaidState::Ready as u8 && raid.loot_ready && raid.privacy_mask == all, GameError::BadState);
        require!(ctx.remaining_accounts.len() == n, GameError::AccountMismatch);
        let mut ps: Vec<Account<PlayerState>> = Vec::with_capacity(n);
        for (i, ai) in ctx.remaining_accounts.iter().enumerate() {
            let mut p: Account<PlayerState> = Account::try_from(ai)?;
            require!(p.raid == raid.key() && p.owner == raid.players[i], GameError::AccountMismatch);
            p.index = i as u8;
            ps.push(p);
        }
        {
            let mut refs: Vec<&mut PlayerState> = ps.iter_mut().map(|a| &mut **a).collect();
            sim::start(raid, &mut refs);
        }
        for p in ps.iter() { p.exit(&crate::ID)?; }
        raid.last_tick_slot = Clock::get()?.slot;
        emit!(RaidStarted { raid: raid.key() });
        Ok(())
    }

    /// Schedules the 20 Hz world tick as a MagicBlock crank inside the rollup.
    /// Remaining accounts: PlayerStates then Bags, in raid order.
    pub fn schedule_tick<'info>(ctx: Context<'info, ScheduleTick<'info>>) -> Result<()> {
        let raid = &ctx.accounts.raid;
        require!(raid.state == RaidState::Live as u8, GameError::BadState);
        let n = raid.player_count as usize;
        require!(ctx.remaining_accounts.len() == 2 * n, GameError::AccountMismatch);
        let mut metas = vec![AccountMeta::new(raid.key(), false), AccountMeta::new(ctx.accounts.raid_log.key(), false)];
        let mut infos = vec![ctx.accounts.payer.to_account_info(), raid.to_account_info(), ctx.accounts.raid_log.to_account_info()];
        for (k, a) in ctx.remaining_accounts.iter().enumerate() {
            metas.push(if k < n { AccountMeta::new(a.key(), false) } else { AccountMeta::new_readonly(a.key(), false) });
            infos.push(a.clone());
        }
        let tick_ix = Instruction { program_id: crate::ID, accounts: metas, data: anchor_lang::InstructionData::data(&instruction::Tick {}) };
        let mut sched_metas = vec![AccountMeta::new(ctx.accounts.payer.key(), true)];
        sched_metas.extend(infos[1..].iter().map(|a| AccountMeta { pubkey: a.key(), is_signer: false, is_writable: a.is_writable }));
        let sched = Instruction::new_with_bincode(
            MAGIC_PROGRAM_ID,
            &MagicBlockInstruction::ScheduleTask(ScheduleTaskArgs {
                task_id: raid.raid_id as i64,
                execution_interval_millis: raid.rules.tick_ms as i64,
                iterations: raid.rules.raid_end_tick as i64 + 200,
                instructions: vec![tick_ix],
            }),
            sched_metas,
        );
        anchor_lang::solana_program::program::invoke(&sched, &infos)?;
        Ok(())
    }

    /// World tick (crank). Permissionless but rate-limited by slot, so nobody can speed up a raid.
    /// Remaining accounts: all PlayerStates (writable) then all Bags (read-only), in raid order.
    /// Bags are read to pick the Collector's target; only the chosen index becomes public.
    pub fn tick<'info>(ctx: Context<'info, Tick<'info>>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        if raid.state != RaidState::Live as u8 { return Ok(()); }
        let n = raid.player_count as usize;
        require!(ctx.remaining_accounts.len() == 2 * n, GameError::AccountMismatch);
        let rk = raid.key();
        let mut ps: Vec<Account<PlayerState>> = Vec::with_capacity(n);
        let mut values = [0u64; MAX_PLAYERS];
        for i in 0..n {
            let p: Account<PlayerState> = Account::try_from(&ctx.remaining_accounts[i])?;
            require!(p.raid == rk && p.owner == raid.players[i] && p.index as usize == i, GameError::AccountMismatch);
            let b: Account<Bag> = Account::try_from(&ctx.remaining_accounts[n + i])?;
            require!(b.raid == rk && b.owner == raid.players[i], GameError::AccountMismatch);
            values[i] = b.value();
            ps.push(p);
        }
        let slot = Clock::get()?.slot;
        let advanced = {
            let mut refs: Vec<&mut PlayerState> = ps.iter_mut().map(|a| &mut **a).collect();
            sim::tick(raid, &mut refs, &values[..n], Some(&mut ctx.accounts.raid_log), slot)
        };
        if advanced { for p in ps.iter() { p.exit(&crate::ID)?; } }
        Ok(())
    }

    // ============================================================ in-raid actions (session key, no popups)

    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn input(ctx: Context<Act>, tick: u32, counter: u64, mx: i16, my: i16, sprint: bool, aim_x: i16, aim_y: i16) -> Result<()> {
        sim::apply_input(&ctx.accounts.raid, &mut ctx.accounts.player, tick, counter, mx, my, sprint, aim_x, aim_y)
    }

    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn fire(ctx: Context<Fire>, fire_tick: u32, aim_x: i16, aim_y: i16) -> Result<()> {
        let a = ctx.accounts;
        let raid = &a.raid;
        let out = match a.target.as_mut() {
            Some(t) => sim::fire(raid, &mut a.player, Some(&mut **t), fire_tick, aim_x, aim_y)?,
            None => sim::fire(raid, &mut a.player, None, fire_tick, aim_x, aim_y)?,
        };
        if out.killed {
            let t = a.target.as_ref().unwrap();
            sim::log_kill(&mut a.raid_log, Kill { tick: raid.tick, killer: a.player.index, victim: t.index, cause: Cause::Shot as u8, weapon: a.player.weapons[a.player.active as usize], bag_dropped: t.bag_nonempty });
        }
        emit!(Shot { raid: raid.key(), shooter: a.player.index, target: a.target.as_ref().map_or(NONE, |t| t.index), hit: out.hit, damage: out.damage as u16, killed: out.killed, tick: raid.tick });
        Ok(())
    }

    /// 0 = reload, 1 = swap weapon.
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn weapon_action(ctx: Context<Act>, action: u8) -> Result<()> {
        match action {
            0 => sim::reload(&ctx.accounts.raid, &mut ctx.accounts.player),
            _ => sim::swap(&ctx.accounts.raid, &mut ctx.accounts.player),
        }
    }

    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn toggle_door(ctx: Context<ActRaidMut>, door: u8) -> Result<()> {
        let c = ctx.accounts.raid.collector;
        let p = &ctx.accounts.player;
        sim::toggle_door(&mut ctx.accounts.raid, p, &[(c.x, c.y)], door as usize)
    }

    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn start_open(ctx: Context<Act>, crate_idx: u8) -> Result<()> {
        sim::start_open(&ctx.accounts.raid, &mut ctx.accounts.player, crate_idx)
    }

    /// After 2 s: the crate's private VRF result goes into the bag (overflow into `pouch_k`).
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn finish_open(ctx: Context<FinishOpen>, pouch_k: u8) -> Result<()> {
        let a = ctx.accounts;
        let owner = a.player.owner;
        let idx = a.player.index as usize * 2 + pouch_k as usize;
        let pouch = match a.pouch.as_mut() {
            Some(p) => {
                let (pda, _) = Pubkey::find_program_address(&[POUCH_SEED, a.raid.key().as_ref(), owner.as_ref(), &[pouch_k]], &crate::ID);
                require_keys_eq!(pda, p.key(), GameError::AccountMismatch);
                Some((&mut ***p, idx))
            }
            None => None,
        };
        sim::finish_open(&mut a.raid, &a.secret, &mut a.player, &mut a.bag, pouch)
    }

    /// Drop a bag item into one of your two pouches at your feet (`pouch_k` 0 or 1).
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn drop_item(ctx: Context<PouchAct>, slot: u8, pouch_k: u8) -> Result<()> {
        let a = ctx.accounts;
        let (pda, _) = Pubkey::find_program_address(&[POUCH_SEED, a.raid.key().as_ref(), a.player.owner.as_ref(), &[pouch_k]], &crate::ID);
        require_keys_eq!(pda, a.pouch.key(), GameError::AccountMismatch);
        let idx = a.player.index as usize * 2 + pouch_k as usize;
        sim::drop_item(&mut a.raid, &mut a.player, &mut a.bag, &mut a.pouch, idx, slot as usize)
    }

    /// Pick up any pouch on the ground. `pouch_owner_index` * 2 + pouch_k identifies it.
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn pickup_pouch(ctx: Context<PouchAct>, pouch_owner_index: u8, pouch_k: u8) -> Result<()> {
        let a = ctx.accounts;
        let oi = pouch_owner_index as usize;
        require!(oi < a.raid.player_count as usize && pouch_k < 2, GameError::BadIndex);
        let (pda, _) = Pubkey::find_program_address(&[POUCH_SEED, a.raid.key().as_ref(), a.raid.players[oi].as_ref(), &[pouch_k]], &crate::ID);
        require_keys_eq!(pda, a.pouch.key(), GameError::AccountMismatch);
        sim::pickup_pouch(&mut a.raid, &mut a.player, &mut a.bag, &mut a.pouch, oi * 2 + pouch_k as usize)?;
        Ok(())
    }

    /// Loot a dead player's bag where they fell.
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn pickup_body(ctx: Context<PickupBody>) -> Result<()> {
        let a = ctx.accounts;
        sim::pickup_body(&a.raid, &mut a.player, &mut a.bag, &mut a.victim, &mut a.victim_bag)?;
        Ok(())
    }

    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn use_item(ctx: Context<BagAct>, slot: u8) -> Result<()> {
        let a = ctx.accounts;
        sim::use_item(&mut a.raid, &mut a.player, &mut a.bag, slot as usize)
    }

    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn start_extract(ctx: Context<Act>, exit_slot: u8) -> Result<()> {
        sim::start_extract(&ctx.accounts.raid, &mut ctx.accounts.player, exit_slot)
    }

    /// After 5 s in the exit: you're out, and your bag is committed to Solana (public from now on).
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn extract(ctx: Context<Extract>) -> Result<()> {
        sim::finish_extract(&ctx.accounts.raid, &mut ctx.accounts.player)?;
        ctx.accounts.player.exit(&crate::ID)?;
        ctx.accounts.bag.exit(&crate::ID)?;
        MagicIntentBundleBuilder::new(
            ctx.accounts.signer.to_account_info(),
            ctx.accounts.magic_context.to_account_info(),
            ctx.accounts.magic_program.to_account_info(),
        )
        .commit(&[ctx.accounts.player.to_account_info(), ctx.accounts.bag.to_account_info()])
        .build_and_invoke()?;
        emit!(Extracted { raid: ctx.accounts.raid.key(), player: ctx.accounts.player.index, tick: ctx.accounts.raid.tick });
        Ok(())
    }

    // ============================================================ end (Private ER -> Solana)

    /// After the raid ends: close a player's permissions and commit + undelegate their accounts.
    pub fn end_raid_player<'info>(ctx: Context<'info, EndRaidPlayer<'info>>) -> Result<()> {
        let a = &ctx.accounts;
        require!(a.raid.state == RaidState::Ended as u8, GameError::BadState);
        let rk = a.raid.key();
        let owner = a.player.owner;
        let close = |acc: AccountInfo<'info>, perm: AccountInfo<'info>, seeds: &[&[u8]]| -> Result<()> {
            if perm.lamports() == 0 { return Ok(()); }
            CloseEphemeralPermissionCpi {
                payer: acc.clone(), permissioned_account: acc.clone(), permission: perm,
                vault: a.ephemeral_vault.to_account_info(), magic_program: a.magic_program.to_account_info(),
                permission_program: a.permission_program.to_account_info(), authority: acc, authority_is_signer: false,
            }.invoke_signed(&[seeds])?;
            Ok(())
        };
        close(a.bag.to_account_info(), a.bag_permission.to_account_info(), &[BAG_SEED, rk.as_ref(), owner.as_ref(), &[a.bag.bump]])?;
        close(a.pouch0.to_account_info(), a.pouch0_permission.to_account_info(), &[POUCH_SEED, rk.as_ref(), owner.as_ref(), &[0], &[a.pouch0.bump]])?;
        close(a.pouch1.to_account_info(), a.pouch1_permission.to_account_info(), &[POUCH_SEED, rk.as_ref(), owner.as_ref(), &[1], &[a.pouch1.bump]])?;
        let i = a.player.index as usize;
        require!(i < a.raid.player_count as usize, GameError::BadIndex);
        ctx.accounts.raid.undelegated_mask |= 1 << i;
        let a = &ctx.accounts;
        MagicIntentBundleBuilder::new(a.payer.to_account_info(), a.magic_context.to_account_info(), a.magic_program.to_account_info())
            .commit_and_undelegate(&[a.player.to_account_info(), a.bag.to_account_info(), a.pouch0.to_account_info(), a.pouch1.to_account_info()])
            .build_and_invoke()?;
        Ok(())
    }

    /// Final commit: Raid, RaidLog and RaidSecret (crate contents, now public for verification).
    pub fn end_raid(ctx: Context<EndRaid>) -> Result<()> {
        let a = &ctx.accounts;
        let all = ((1u16 << a.raid.player_count) - 1) as u8;
        require!(a.raid.state == RaidState::Ended as u8 && a.raid.undelegated_mask == all, GameError::BadState);
        if a.secret_permission.lamports() > 0 {
            let rk = a.raid.key();
            let bump = [ctx.bumps.secret];
            CloseEphemeralPermissionCpi {
                payer: a.secret.to_account_info(), permissioned_account: a.secret.to_account_info(), permission: a.secret_permission.to_account_info(),
                vault: a.ephemeral_vault.to_account_info(), magic_program: a.magic_program.to_account_info(),
                permission_program: a.permission_program.to_account_info(), authority: a.secret.to_account_info(), authority_is_signer: false,
            }.invoke_signed(&[&[SECRET_SEED, rk.as_ref(), &bump]])?;
        }
        MagicIntentBundleBuilder::new(a.payer.to_account_info(), a.magic_context.to_account_info(), a.magic_program.to_account_info())
            .commit_and_undelegate(&[a.raid.to_account_info(), a.raid_log.to_account_info(), a.secret.to_account_info()])
            .build_and_invoke()?;
        Ok(())
    }

    // ============================================================ settle (Solana)

    /// Pays one player's extracted bag from the vault. Anyone can call it, and retry it.
    pub fn settle_player(ctx: Context<SettlePlayer>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        require!(raid.state == RaidState::Ended as u8, GameError::BadState);
        let p = &mut ctx.accounts.player;
        require!(!p.settled, GameError::AlreadySettled);
        let i = p.index as usize;
        require!(i < raid.player_count as usize && raid.players[i] == p.owner, GameError::AccountMismatch);
        let amount = sim::payout_for(raid, p, &ctx.accounts.bag);
        if amount > 0 {
            let bump = [ctx.bumps.vault_authority];
            let seeds = vault_signer(&bump);
            dead_drop_vault::cpi::pay_out(
                CpiContext::new_with_signer(ctx.accounts.vault_program.key(), dead_drop_vault::cpi::accounts::PayFromVault {
                    game_authority: ctx.accounts.vault_authority.to_account_info(), state: ctx.accounts.vault_state.to_account_info(),
                    pot: ctx.accounts.pot.to_account_info(), to_ata: ctx.accounts.owner_ata.to_account_info(),
                    vault_tokens: ctx.accounts.vault_tokens.to_account_info(), token_program: ctx.accounts.token_program.to_account_info(),
                }, &[&seeds]),
                amount,
            )?;
        }
        p.settled = true;
        p.payout = amount;
        raid.settled_mask |= 1 << i;
        raid.total_paid = raid.total_paid.checked_add(amount).ok_or(GameError::Overflow)?;
        emit!(PlayerSettled { raid: raid.key(), owner: p.owner, extracted: p.status == Status::Extracted as u8, payout: amount });
        Ok(())
    }

    /// Everything not paid rolls into the next raid at this level. Writes the final record.
    pub fn finalize_raid(ctx: Context<FinalizeRaid>) -> Result<()> {
        let raid = &mut ctx.accounts.raid;
        let all = ((1u16 << raid.player_count) - 1) as u8;
        require!(raid.state == RaidState::Ended as u8, GameError::BadState);
        require!(raid.settled_mask == all, GameError::NotAllSettled);
        let bump = [ctx.bumps.vault_authority];
        let seeds = vault_signer(&bump);
        dead_drop_vault::cpi::close_pot(
            CpiContext::new_with_signer(ctx.accounts.vault_program.key(), dead_drop_vault::cpi::accounts::ClosePot {
                game_authority: ctx.accounts.vault_authority.to_account_info(), state: ctx.accounts.vault_state.to_account_info(),
                pot: ctx.accounts.pot.to_account_info(), rollover: ctx.accounts.rollover.to_account_info(),
            }, &[&seeds]),
        )?;
        raid.total_rolled_over = if raid.points_mode { 0 } else { raid.pool_total - raid.total_paid };
        raid.state = RaidState::Settled as u8;
        emit!(RaidSettled { raid: raid.key(), paid: raid.total_paid, rolled_over: raid.total_rolled_over });
        Ok(())
    }
}

// VRF request contexts live here: the #[vrf] macro's helper method is private to its module.
#[vrf]
#[derive(Accounts)]
pub struct LockRaid<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    /// CHECK: game's vault authority PDA
    #[account(seeds = [VAULT_AUTH_SEED], bump)]
    pub vault_authority: UncheckedAccount<'info>,
    /// CHECK: vault state (mut: reserve/house/season buckets)
    #[account(mut)]
    pub vault_state: UncheckedAccount<'info>,
    /// CHECK: raid pot
    #[account(mut)]
    pub pot: UncheckedAccount<'info>,
    /// CHECK: rollover for the raid's level
    #[account(mut)]
    pub rollover: UncheckedAccount<'info>,
    pub vault_program: Program<'info, DeadDropVault>,
    /// CHECK: base-layer VRF queue
    #[account(mut, address = ephemeral_rollups_sdk::vrf::consts::DEFAULT_QUEUE)]
    pub oracle_queue: UncheckedAccount<'info>,
    /// CHECK: slot hashes sysvar
    #[account(address = SLOT_HASHES)]
    pub slot_hashes: UncheckedAccount<'info>,
}

#[vrf]
#[derive(Accounts)]
pub struct RequestLoot<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    pub raid: Box<Account<'info, Raid>>,
    #[account(seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: Box<Account<'info, RaidSecret>>,
    /// CHECK: ephemeral VRF queue
    #[account(mut, address = ephemeral_rollups_sdk::vrf::consts::DEFAULT_EPHEMERAL_QUEUE)]
    pub oracle_queue: UncheckedAccount<'info>,
    /// CHECK: slot hashes sysvar
    #[account(address = SLOT_HASHES)]
    pub slot_hashes: UncheckedAccount<'info>,
}

#[event] pub struct RaidCreated { pub raid: Pubkey, pub raid_id: u64, pub mode: u8, pub entry_fee: u64, pub host: Pubkey }
#[event] pub struct PlayerJoined { pub raid: Pubkey, pub owner: Pubkey, pub is_bot: bool }
#[event] pub struct RaidLocked { pub raid: Pubkey, pub seed: [u8; 32], pub pool_total: u64, pub crates: u8 }
#[event] pub struct RaidStarted { pub raid: Pubkey }
#[event] pub struct Shot { pub raid: Pubkey, pub shooter: u8, pub target: u8, pub hit: bool, pub damage: u16, pub killed: bool, pub tick: u32 }
#[event] pub struct Extracted { pub raid: Pubkey, pub player: u8, pub tick: u32 }
#[event] pub struct PlayerSettled { pub raid: Pubkey, pub owner: Pubkey, pub extracted: bool, pub payout: u64 }
#[event] pub struct RaidSettled { pub raid: Pubkey, pub paid: u64, pub rolled_over: u64 }
