//! dead_drop_vault: the only Dead Drop program that holds tokens.
//!
//! Rules (all enforced here, not in the game program):
//! - Tokens sit in one vault token account owned by the `VaultState` PDA.
//! - Every token is accounted to exactly one bucket: reserve, house, season, a rollover pot
//!   (per entry level), or a raid pot (escrow before lock, pool - paid after lock).
//! - Only the game program's `vault_authority` PDA can move tokens between raid buckets,
//!   and a raid can never pay out more than its pool.
//! - Nothing here is ever delegated to a rollup.
//! - Devnet only: `faucet` mints test tokens. There is no mainnet configuration in this repo.
use anchor_lang::prelude::*;
use anchor_spl::associated_token::AssociatedToken;
use anchor_spl::token::{self, Mint, MintTo, Token, TokenAccount, Transfer};

declare_id!("GHoNCjGn2vz6DxcB4UAFJi1NgoV8ovPZDvf26gtwvpiC");

pub const STATE_SEED: &[u8] = b"vault_state";
pub const TOKENS_SEED: &[u8] = b"vault_tokens";
pub const MINT_SEED: &[u8] = b"mint";
pub const POT_SEED: &[u8] = b"pot";
pub const ROLLOVER_SEED: &[u8] = b"rollover";
pub const FAUCET_SEED: &[u8] = b"faucet";

/// Entry fee split at lock (PRD Economy rules): 85% loot pool, 10% house, 5% season.
pub const POOL_BPS: u64 = 8_500;
pub const HOUSE_BPS: u64 = 1_000;

#[program]
pub mod dead_drop_vault {
    use super::*;

    /// Creates the vault state, the devnet test mint and the vault token account.
    pub fn init_vault(ctx: Context<InitVault>, game_authority: Pubkey, faucet_amount: u64, faucet_cooldown_s: i64) -> Result<()> {
        let s = &mut ctx.accounts.state;
        s.admin = ctx.accounts.admin.key();
        s.mint = ctx.accounts.mint.key();
        s.game_authority = game_authority;
        s.faucet_amount = faucet_amount;
        s.faucet_cooldown_s = faucet_cooldown_s;
        s.bump = ctx.bumps.state;
        Ok(())
    }

    pub fn set_game_authority(ctx: Context<Admin>, game_authority: Pubkey) -> Result<()> {
        ctx.accounts.state.game_authority = game_authority;
        Ok(())
    }

    /// Devnet test-token faucet. Rate limited per wallet.
    pub fn faucet(ctx: Context<Faucet>) -> Result<()> {
        let now = Clock::get()?.unix_timestamp;
        let rec = &mut ctx.accounts.record;
        let s = &ctx.accounts.state;
        require!(rec.last_ts == 0 || now - rec.last_ts >= s.faucet_cooldown_s, VaultError::FaucetCooldown);
        rec.last_ts = now;
        let seeds: &[&[u8]] = &[STATE_SEED, &[s.bump]];
        token::mint_to(
            CpiContext::new_with_signer(ctx.accounts.token_program.key(), MintTo {
                mint: ctx.accounts.mint.to_account_info(),
                to: ctx.accounts.user_ata.to_account_info(),
                authority: ctx.accounts.state.to_account_info(),
            }, &[seeds]),
            s.faucet_amount,
        )
    }

    /// Anyone can top up the Free Play reserve (pays loot for raids with no entry fee).
    pub fn fund_reserve(ctx: Context<FundReserve>, amount: u64) -> Result<()> {
        token::transfer(CpiContext::new(ctx.accounts.token_program.key(), Transfer {
            from: ctx.accounts.funder_ata.to_account_info(),
            to: ctx.accounts.vault_tokens.to_account_info(),
            authority: ctx.accounts.funder.to_account_info(),
        }), amount)?;
        ctx.accounts.state.reserve = ctx.accounts.state.reserve.checked_add(amount).ok_or(VaultError::Overflow)?;
        Ok(())
    }

    // ---------------- game-authority instructions (CPI from dead_drop_game) ----------------

    pub fn open_pot(ctx: Context<OpenPot>, raid: Pubkey, level: u8) -> Result<()> {
        let p = &mut ctx.accounts.pot;
        p.raid = raid;
        p.level = level;
        p.state = PotState::Open as u8;
        p.bump = ctx.bumps.pot;
        let r = &mut ctx.accounts.rollover;
        r.level = level;
        Ok(())
    }

    pub fn deposit_entry(ctx: Context<DepositEntry>, amount: u64) -> Result<()> {
        require!(ctx.accounts.pot.state == PotState::Open as u8, VaultError::PotNotOpen);
        token::transfer(CpiContext::new(ctx.accounts.token_program.key(), Transfer {
            from: ctx.accounts.player_ata.to_account_info(),
            to: ctx.accounts.vault_tokens.to_account_info(),
            authority: ctx.accounts.player.to_account_info(),
        }), amount)?;
        let p = &mut ctx.accounts.pot;
        p.escrow = p.escrow.checked_add(amount).ok_or(VaultError::Overflow)?;
        Ok(())
    }

    pub fn refund_entry(ctx: Context<PayFromVault>, amount: u64) -> Result<()> {
        require!(ctx.accounts.pot.state == PotState::Open as u8, VaultError::PotNotOpen);
        let p = &mut ctx.accounts.pot;
        p.escrow = p.escrow.checked_sub(amount).ok_or(VaultError::Overdraw)?;
        transfer_out(&ctx.accounts.state, &ctx.accounts.vault_tokens, &ctx.accounts.to_ata, &ctx.accounts.token_program, amount)
    }

    /// Splits escrow, pulls the level's rollover and Free Play funding into the pool. Pool is fixed after this.
    pub fn lock_pot(ctx: Context<LockPot>, free_play_amount: u64) -> Result<()> {
        let p = &mut ctx.accounts.pot;
        require!(p.state == PotState::Open as u8, VaultError::PotNotOpen);
        let s = &mut ctx.accounts.state;
        let r = &mut ctx.accounts.rollover;
        let to_pool = (p.escrow as u128 * POOL_BPS as u128 / 10_000) as u64;
        let to_house = (p.escrow as u128 * HOUSE_BPS as u128 / 10_000) as u64;
        let to_season = p.escrow - to_pool - to_house; // remainder, so nothing is lost to rounding
        let from_reserve = free_play_amount.min(s.reserve);
        s.reserve -= from_reserve;
        s.house = s.house.checked_add(to_house).ok_or(VaultError::Overflow)?;
        s.season = s.season.checked_add(to_season).ok_or(VaultError::Overflow)?;
        p.pool = to_pool.checked_add(r.amount).and_then(|v| v.checked_add(from_reserve)).ok_or(VaultError::Overflow)?;
        p.from_rollover = r.amount;
        p.from_reserve = from_reserve;
        r.amount = 0;
        p.escrow = 0;
        p.state = PotState::Locked as u8;
        emit!(PotLocked { raid: p.raid, pool: p.pool, house: to_house, season: to_season, from_rollover: p.from_rollover, from_reserve });
        Ok(())
    }

    /// Pays an extracted bag. Can never exceed what is left in the pool.
    pub fn pay_out(ctx: Context<PayFromVault>, amount: u64) -> Result<()> {
        let p = &mut ctx.accounts.pot;
        require!(p.state == PotState::Locked as u8, VaultError::PotNotLocked);
        let paid = p.paid.checked_add(amount).ok_or(VaultError::Overflow)?;
        require!(paid <= p.pool, VaultError::Overdraw);
        p.paid = paid;
        transfer_out(&ctx.accounts.state, &ctx.accounts.vault_tokens, &ctx.accounts.to_ata, &ctx.accounts.token_program, amount)
    }

    /// Everything not paid out rolls into the next raid at the same level. The house never keeps it.
    pub fn close_pot(ctx: Context<ClosePot>) -> Result<()> {
        let p = &mut ctx.accounts.pot;
        require!(p.state == PotState::Locked as u8, VaultError::PotNotLocked);
        let rest = p.pool - p.paid;
        let r = &mut ctx.accounts.rollover;
        r.amount = r.amount.checked_add(rest).ok_or(VaultError::Overflow)?;
        p.rolled_over = rest;
        p.state = PotState::Closed as u8;
        emit!(PotClosed { raid: p.raid, paid: p.paid, rolled_over: rest });
        Ok(())
    }

    /// Admin withdraws house share (not raid money). Can't touch pools, rollover or reserve.
    pub fn withdraw_house(ctx: Context<WithdrawHouse>, amount: u64) -> Result<()> {
        let s = &mut ctx.accounts.state;
        s.house = s.house.checked_sub(amount).ok_or(VaultError::Overdraw)?;
        transfer_out(&ctx.accounts.state, &ctx.accounts.vault_tokens, &ctx.accounts.to_ata, &ctx.accounts.token_program, amount)
    }
}

fn transfer_out<'info>(
    state: &Account<'info, VaultState>,
    vault_tokens: &Account<'info, TokenAccount>,
    to: &Account<'info, TokenAccount>,
    token_program: &Program<'info, Token>,
    amount: u64,
) -> Result<()> {
    let seeds: &[&[u8]] = &[STATE_SEED, &[state.bump]];
    token::transfer(CpiContext::new_with_signer(token_program.key(), Transfer {
        from: vault_tokens.to_account_info(),
        to: to.to_account_info(),
        authority: state.to_account_info(),
    }, &[seeds]), amount)
}

#[account]
#[derive(InitSpace)]
pub struct VaultState {
    pub admin: Pubkey,
    pub mint: Pubkey,
    /// dead_drop_game's `vault_authority` PDA.
    pub game_authority: Pubkey,
    pub reserve: u64,
    pub house: u64,
    pub season: u64,
    pub faucet_amount: u64,
    pub faucet_cooldown_s: i64,
    pub bump: u8,
}

#[repr(u8)]
pub enum PotState { Open = 0, Locked = 1, Closed = 2 }

#[account]
#[derive(InitSpace)]
pub struct RaidPot {
    pub raid: Pubkey,
    pub level: u8,
    pub state: u8,
    pub escrow: u64,
    pub pool: u64,
    pub paid: u64,
    pub from_rollover: u64,
    pub from_reserve: u64,
    pub rolled_over: u64,
    pub bump: u8,
}

#[account]
#[derive(InitSpace)]
pub struct Rollover {
    pub level: u8,
    pub amount: u64,
}

#[account]
#[derive(InitSpace)]
pub struct FaucetRecord {
    pub last_ts: i64,
}

#[event]
pub struct PotLocked { pub raid: Pubkey, pub pool: u64, pub house: u64, pub season: u64, pub from_rollover: u64, pub from_reserve: u64 }
#[event]
pub struct PotClosed { pub raid: Pubkey, pub paid: u64, pub rolled_over: u64 }

#[derive(Accounts)]
pub struct InitVault<'info> {
    #[account(mut)]
    pub admin: Signer<'info>,
    #[account(init, payer = admin, space = 8 + VaultState::INIT_SPACE, seeds = [STATE_SEED], bump)]
    pub state: Account<'info, VaultState>,
    #[account(init, payer = admin, seeds = [MINT_SEED], bump, mint::decimals = 6, mint::authority = state)]
    pub mint: Account<'info, Mint>,
    #[account(init, payer = admin, seeds = [TOKENS_SEED], bump, token::mint = mint, token::authority = state)]
    pub vault_tokens: Account<'info, TokenAccount>,
    pub token_program: Program<'info, Token>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct Admin<'info> {
    pub admin: Signer<'info>,
    #[account(mut, seeds = [STATE_SEED], bump = state.bump, has_one = admin)]
    pub state: Account<'info, VaultState>,
}

#[derive(Accounts)]
pub struct Faucet<'info> {
    #[account(mut)]
    pub user: Signer<'info>,
    #[account(seeds = [STATE_SEED], bump = state.bump, has_one = mint)]
    pub state: Account<'info, VaultState>,
    #[account(mut)]
    pub mint: Account<'info, Mint>,
    #[account(init_if_needed, payer = user, associated_token::mint = mint, associated_token::authority = user)]
    pub user_ata: Account<'info, TokenAccount>,
    #[account(init_if_needed, payer = user, space = 8 + FaucetRecord::INIT_SPACE, seeds = [FAUCET_SEED, user.key().as_ref()], bump)]
    pub record: Account<'info, FaucetRecord>,
    pub token_program: Program<'info, Token>,
    pub associated_token_program: Program<'info, AssociatedToken>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct FundReserve<'info> {
    pub funder: Signer<'info>,
    #[account(mut, seeds = [STATE_SEED], bump = state.bump)]
    pub state: Account<'info, VaultState>,
    #[account(mut, token::mint = state.mint)]
    pub funder_ata: Account<'info, TokenAccount>,
    #[account(mut, seeds = [TOKENS_SEED], bump)]
    pub vault_tokens: Account<'info, TokenAccount>,
    pub token_program: Program<'info, Token>,
}

#[derive(Accounts)]
#[instruction(raid: Pubkey, level: u8)]
pub struct OpenPot<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    #[account(address = state.game_authority @ VaultError::NotGame)]
    pub game_authority: Signer<'info>,
    #[account(seeds = [STATE_SEED], bump = state.bump)]
    pub state: Account<'info, VaultState>,
    #[account(init, payer = payer, space = 8 + RaidPot::INIT_SPACE, seeds = [POT_SEED, raid.as_ref()], bump)]
    pub pot: Account<'info, RaidPot>,
    #[account(init_if_needed, payer = payer, space = 8 + Rollover::INIT_SPACE, seeds = [ROLLOVER_SEED, &[level]], bump)]
    pub rollover: Account<'info, Rollover>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct DepositEntry<'info> {
    pub player: Signer<'info>,
    #[account(address = state.game_authority @ VaultError::NotGame)]
    pub game_authority: Signer<'info>,
    #[account(seeds = [STATE_SEED], bump = state.bump)]
    pub state: Account<'info, VaultState>,
    #[account(mut, seeds = [POT_SEED, pot.raid.as_ref()], bump = pot.bump)]
    pub pot: Account<'info, RaidPot>,
    #[account(mut, token::mint = state.mint, token::authority = player)]
    pub player_ata: Account<'info, TokenAccount>,
    #[account(mut, seeds = [TOKENS_SEED], bump)]
    pub vault_tokens: Account<'info, TokenAccount>,
    pub token_program: Program<'info, Token>,
}

#[derive(Accounts)]
pub struct PayFromVault<'info> {
    #[account(address = state.game_authority @ VaultError::NotGame)]
    pub game_authority: Signer<'info>,
    #[account(seeds = [STATE_SEED], bump = state.bump)]
    pub state: Account<'info, VaultState>,
    #[account(mut, seeds = [POT_SEED, pot.raid.as_ref()], bump = pot.bump)]
    pub pot: Account<'info, RaidPot>,
    #[account(mut, token::mint = state.mint)]
    pub to_ata: Account<'info, TokenAccount>,
    #[account(mut, seeds = [TOKENS_SEED], bump)]
    pub vault_tokens: Account<'info, TokenAccount>,
    pub token_program: Program<'info, Token>,
}

#[derive(Accounts)]
pub struct LockPot<'info> {
    #[account(address = state.game_authority @ VaultError::NotGame)]
    pub game_authority: Signer<'info>,
    #[account(mut, seeds = [STATE_SEED], bump = state.bump)]
    pub state: Account<'info, VaultState>,
    #[account(mut, seeds = [POT_SEED, pot.raid.as_ref()], bump = pot.bump)]
    pub pot: Account<'info, RaidPot>,
    #[account(mut, seeds = [ROLLOVER_SEED, &[pot.level]], bump)]
    pub rollover: Account<'info, Rollover>,
}

#[derive(Accounts)]
pub struct ClosePot<'info> {
    #[account(address = state.game_authority @ VaultError::NotGame)]
    pub game_authority: Signer<'info>,
    #[account(seeds = [STATE_SEED], bump = state.bump)]
    pub state: Account<'info, VaultState>,
    #[account(mut, seeds = [POT_SEED, pot.raid.as_ref()], bump = pot.bump)]
    pub pot: Account<'info, RaidPot>,
    #[account(mut, seeds = [ROLLOVER_SEED, &[pot.level]], bump)]
    pub rollover: Account<'info, Rollover>,
}

#[derive(Accounts)]
pub struct WithdrawHouse<'info> {
    pub admin: Signer<'info>,
    #[account(mut, seeds = [STATE_SEED], bump = state.bump, has_one = admin)]
    pub state: Account<'info, VaultState>,
    #[account(mut, token::mint = state.mint)]
    pub to_ata: Account<'info, TokenAccount>,
    #[account(mut, seeds = [TOKENS_SEED], bump)]
    pub vault_tokens: Account<'info, TokenAccount>,
    pub token_program: Program<'info, Token>,
}

#[error_code]
pub enum VaultError {
    #[msg("only the game program's vault authority can do this")]
    NotGame,
    #[msg("raid pot is not open")]
    PotNotOpen,
    #[msg("raid pot is not locked")]
    PotNotLocked,
    #[msg("would pay out more than the pool holds")]
    Overdraw,
    #[msg("arithmetic overflow")]
    Overflow,
    #[msg("faucet cooldown")]
    FaucetCooldown,
}
