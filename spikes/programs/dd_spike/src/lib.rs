//! Phase 0 throwaway spike program. NOT production code.
//! Answers three questions on devnet:
//!  1. Throughput: how fast can 8 clients push `input` frames through one rollup session?
//!  2. Tick: can a MagicBlock crank call `tick` 10-20x/s inside the rollup?
//!  3. Private bags: can `tick` read private (permissioned) bag accounts in the TEE rollup
//!     and publish only the richest owner, while outside readers can't see the bag values?
use anchor_lang::prelude::*;
use anchor_lang::solana_program::instruction::{AccountMeta, Instruction};
use anchor_lang::system_program::{transfer, Transfer};
use ephemeral_rollups_sdk::access_control::{
    instructions::CreateEphemeralPermissionCpi,
    structs::{EphemeralMembersArgs, EphemeralPermission, Member, PERMISSION_SEED, TX_LOGS_FLAG, TX_MESSAGE_FLAG, TX_BALANCES_FLAG},
};
use ephemeral_rollups_sdk::anchor::{commit, delegate, ephemeral};
use ephemeral_rollups_sdk::consts::{EPHEMERAL_VAULT_ID, MAGIC_PROGRAM_ID, PERMISSION_PROGRAM_ID};
use ephemeral_rollups_sdk::cpi::DelegateConfig;
use session_keys::{session_auth_or, Session, SessionError, SessionTokenV2};
use magicblock_magic_program_api::{args::ScheduleTaskArgs, instruction::MagicBlockInstruction};
use ephemeral_rollups_sdk::ephem::MagicIntentBundleBuilder;

declare_id!("FESAohNxgR6CkdhoDRj5pSpwAAMe52NQAEPZbMm3K5za");

pub const WORLD: &[u8] = b"world";
pub const PLAYER: &[u8] = b"player";
pub const BAG: &[u8] = b"bag";

#[ephemeral]
#[program]
pub mod dd_spike {
    use super::*;

    // ---------- base layer setup ----------
    pub fn init_world(ctx: Context<InitWorld>, id: u64) -> Result<()> {
        let w = &mut ctx.accounts.world;
        w.id = id;
        w.tick = 0;
        w.richest = Pubkey::default();
        w.last_slot = 0;
        Ok(())
    }

    pub fn init_player(ctx: Context<InitPlayer>) -> Result<()> {
        let p = &mut ctx.accounts.player;
        p.owner = ctx.accounts.owner.key();
        p.world = ctx.accounts.world.key();
        Ok(())
    }

    /// Creates the bag and pre-funds rent for the ephemeral permission account
    /// that `init_bag_permission` creates on the rollup (bag PDA pays for it there).
    pub fn init_bag(ctx: Context<InitBag>) -> Result<()> {
        transfer(
            CpiContext::new(
                ctx.accounts.system_program.key(),
                Transfer { from: ctx.accounts.owner.to_account_info(), to: ctx.accounts.bag.to_account_info() },
            ),
            ephemeral_rollups_sdk::ephemeral_accounts::rent(EphemeralPermission::size_of(1) as u32),
        )?;
        let b = &mut ctx.accounts.bag;
        b.owner = ctx.accounts.owner.key();
        b.world = ctx.accounts.world.key();
        b.value = 0;
        Ok(())
    }

    pub fn delegate_world(ctx: Context<DelegateWorld>, id: u64) -> Result<()> {
        let validator = ctx.remaining_accounts.first().map(|a| a.key());
        ctx.accounts.delegate_world(
            &ctx.accounts.payer,
            &[WORLD, &id.to_le_bytes()],
            DelegateConfig { validator, ..Default::default() },
        )?;
        Ok(())
    }

    pub fn delegate_player(ctx: Context<DelegatePlayer>) -> Result<()> {
        let validator = ctx.remaining_accounts.first().map(|a| a.key());
        let world = ctx.accounts.world.key();
        let owner = ctx.accounts.owner.key();
        ctx.accounts.delegate_player(
            &ctx.accounts.owner,
            &[PLAYER, world.as_ref(), owner.as_ref()],
            DelegateConfig { validator, ..Default::default() },
        )?;
        Ok(())
    }

    pub fn delegate_bag(ctx: Context<DelegateBag>) -> Result<()> {
        let validator = ctx.remaining_accounts.first().map(|a| a.key());
        let world = ctx.accounts.world.key();
        let owner = ctx.accounts.owner.key();
        ctx.accounts.delegate_bag(
            &ctx.accounts.owner,
            &[BAG, world.as_ref(), owner.as_ref()],
            DelegateConfig { validator, ..Default::default() },
        )?;
        Ok(())
    }

    // ---------- rollup ----------
    /// One input frame. Signed by the player's (session) key. Replays rejected by counter.
    pub fn input(ctx: Context<Input>, counter: u64, dx: i8, dy: i8) -> Result<()> {
        let p = &mut ctx.accounts.player;
        require!(counter > p.counter, SpikeError::Replay);
        p.counter = counter;
        p.x = p.x.saturating_add(dx as i32);
        p.y = p.y.saturating_add(dy as i32);
        p.last_tick = ctx.accounts.world.tick;
        Ok(())
    }

    /// Same as `input` but signed by a session key (one wallet approval per raid).
    #[session_auth_or(ctx.accounts.player.owner == ctx.accounts.signer.key(), SessionError::InvalidToken)]
    pub fn input_session(ctx: Context<InputSession>, counter: u64, dx: i8, dy: i8) -> Result<()> {
        let p = &mut ctx.accounts.player;
        require!(counter > p.counter, SpikeError::Replay);
        p.counter = counter;
        p.x = p.x.saturating_add(dx as i32);
        p.y = p.y.saturating_add(dy as i32);
        p.last_tick = ctx.accounts.world.tick;
        Ok(())
    }

    /// Advances the world. Bags are passed as remaining accounts (read only).
    /// Only the richest owner is written to the public world account.
    pub fn tick(ctx: Context<Tick>) -> Result<()> {
        let mut best: (u64, Pubkey) = (0, Pubkey::default());
        for acc in ctx.remaining_accounts.iter() {
            if acc.owner != &crate::ID {
                continue;
            }
            let data = acc.try_borrow_data()?;
            if data.len() < 8 + 32 + 32 + 8 || data[..8] != *Bag::DISCRIMINATOR {
                continue;
            }
            let owner = Pubkey::try_from(&data[8..40]).unwrap();
            let value = u64::from_le_bytes(data[72..80].try_into().unwrap());
            if value > best.0 {
                best = (value, owner);
            }
        }
        let w = &mut ctx.accounts.world;
        w.tick += 1;
        w.richest = best.1;
        w.last_slot = Clock::get()?.slot;
        Ok(())
    }

    /// Owner sets their bag value (stands in for looting a crate).
    pub fn set_bag(ctx: Context<SetBag>, value: u64) -> Result<()> {
        ctx.accounts.bag.value = value;
        Ok(())
    }

    /// Makes the bag private on the TEE rollup: only the owner may read it via RPC.
    pub fn init_bag_permission(ctx: Context<BagPermission>) -> Result<()> {
        if ctx.accounts.permission.lamports() > 0 {
            return Ok(());
        }
        let world = ctx.accounts.bag.world;
        let owner = ctx.accounts.bag.owner;
        let seeds: &[&[u8]] = &[BAG, world.as_ref(), owner.as_ref(), &[ctx.bumps.bag]];
        CreateEphemeralPermissionCpi {
            payer: ctx.accounts.bag.to_account_info(),
            permissioned_account: ctx.accounts.bag.to_account_info(),
            permission: ctx.accounts.permission.to_account_info(),
            vault: ctx.accounts.ephemeral_vault.to_account_info(),
            magic_program: ctx.accounts.magic_program.to_account_info(),
            permission_program: ctx.accounts.permission_program.to_account_info(),
            args: EphemeralMembersArgs {
                is_private: true,
                members: vec![Member { flags: TX_LOGS_FLAG | TX_MESSAGE_FLAG | TX_BALANCES_FLAG, pubkey: owner }],
            },
        }
        .invoke_signed(&[seeds])?;
        Ok(())
    }

    /// Schedules the world tick as a rollup crank. Bag accounts go in remaining accounts.
    pub fn schedule_tick<'info>(ctx: Context<'info, ScheduleTick<'info>>, task_id: i64, interval_ms: i64, iterations: i64) -> Result<()> {
        let mut metas = vec![AccountMeta::new(ctx.accounts.world.key(), false)];
        let mut infos = vec![ctx.accounts.payer.to_account_info(), ctx.accounts.world.to_account_info()];
        for a in ctx.remaining_accounts.iter() {
            metas.push(AccountMeta::new_readonly(a.key(), false));
            infos.push(a.clone());
        }
        let ix = Instruction { program_id: crate::ID, accounts: metas, data: anchor_lang::InstructionData::data(&crate::instruction::Tick {}) };
        // Legacy magic-program ScheduleTask, built by hand (SDK 0.20's `crank` feature does not compile).
        let mut sched_metas = vec![AccountMeta::new(ctx.accounts.payer.key(), true)];
        sched_metas.extend(infos[1..].iter().map(|a| AccountMeta { pubkey: a.key(), is_signer: false, is_writable: a.is_writable }));
        let sched = Instruction::new_with_bincode(
            MAGIC_PROGRAM_ID,
            &MagicBlockInstruction::ScheduleTask(ScheduleTaskArgs { task_id, execution_interval_millis: interval_ms, iterations, instructions: vec![ix] }),
            sched_metas,
        );
        anchor_lang::solana_program::program::invoke(&sched, &infos)?;
        Ok(())
    }

    /// Commit the bag back to Solana (what extraction does). Bag stays delegated.
    pub fn commit_bag(ctx: Context<CommitBag>) -> Result<()> {
        MagicIntentBundleBuilder::new(
            ctx.accounts.payer.to_account_info(),
            ctx.accounts.magic_context.to_account_info(),
            ctx.accounts.magic_program.to_account_info(),
        )
        .commit(&[ctx.accounts.bag.to_account_info()])
        .build_and_invoke()?;
        Ok(())
    }
}

#[account]
pub struct World {
    pub id: u64,
    pub tick: u64,
    pub richest: Pubkey,
    pub last_slot: u64,
}

#[account]
pub struct Player {
    pub owner: Pubkey,
    pub world: Pubkey,
    pub x: i32,
    pub y: i32,
    pub counter: u64,
    pub last_tick: u64,
}

#[account]
pub struct Bag {
    pub owner: Pubkey,
    pub world: Pubkey,
    pub value: u64,
}

#[derive(Accounts)]
#[instruction(id: u64)]
pub struct InitWorld<'info> {
    #[account(init_if_needed, payer = payer, space = 8 + 8 + 8 + 32 + 8, seeds = [WORLD, &id.to_le_bytes()], bump)]
    pub world: Account<'info, World>,
    #[account(mut)]
    pub payer: Signer<'info>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct InitPlayer<'info> {
    pub world: Account<'info, World>,
    #[account(init_if_needed, payer = owner, space = 8 + 32 + 32 + 4 + 4 + 8 + 8, seeds = [PLAYER, world.key().as_ref(), owner.key().as_ref()], bump)]
    pub player: Account<'info, Player>,
    #[account(mut)]
    pub owner: Signer<'info>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct InitBag<'info> {
    pub world: Account<'info, World>,
    #[account(init, payer = owner, space = 8 + 32 + 32 + 8, seeds = [BAG, world.key().as_ref(), owner.key().as_ref()], bump)]
    pub bag: Account<'info, Bag>,
    #[account(mut)]
    pub owner: Signer<'info>,
    pub system_program: Program<'info, System>,
}

#[delegate]
#[derive(Accounts)]
#[instruction(id: u64)]
pub struct DelegateWorld<'info> {
    pub payer: Signer<'info>,
    /// CHECK: world PDA
    #[account(mut, del, seeds = [WORLD, &id.to_le_bytes()], bump)]
    pub world: UncheckedAccount<'info>,
}

#[delegate]
#[derive(Accounts)]
pub struct DelegatePlayer<'info> {
    pub owner: Signer<'info>,
    /// CHECK: world
    pub world: UncheckedAccount<'info>,
    /// CHECK: player PDA
    #[account(mut, del, seeds = [PLAYER, world.key().as_ref(), owner.key().as_ref()], bump)]
    pub player: UncheckedAccount<'info>,
}

#[delegate]
#[derive(Accounts)]
pub struct DelegateBag<'info> {
    pub owner: Signer<'info>,
    /// CHECK: world
    pub world: UncheckedAccount<'info>,
    /// CHECK: bag PDA
    #[account(mut, del, seeds = [BAG, world.key().as_ref(), owner.key().as_ref()], bump)]
    pub bag: UncheckedAccount<'info>,
}

#[derive(Accounts)]
pub struct Input<'info> {
    pub signer: Signer<'info>,
    pub world: Account<'info, World>,
    #[account(mut, has_one = world, constraint = player.owner == signer.key() @ SpikeError::NotOwner)]
    pub player: Account<'info, Player>,
}

#[derive(Accounts, Session)]
pub struct InputSession<'info> {
    pub signer: Signer<'info>,
    pub world: Account<'info, World>,
    #[account(mut, has_one = world)]
    pub player: Account<'info, Player>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts)]
pub struct Tick<'info> {
    #[account(mut)]
    pub world: Account<'info, World>,
}

#[derive(Accounts)]
pub struct SetBag<'info> {
    pub owner: Signer<'info>,
    #[account(mut, has_one = owner)]
    pub bag: Account<'info, Bag>,
}

#[derive(Accounts)]
pub struct BagPermission<'info> {
    #[account(mut, seeds = [BAG, bag.world.as_ref(), bag.owner.as_ref()], bump)]
    pub bag: Account<'info, Bag>,
    /// CHECK: permission PDA
    #[account(mut, seeds = [PERMISSION_SEED, bag.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub permission: UncheckedAccount<'info>,
    /// CHECK: permission program
    #[account(address = PERMISSION_PROGRAM_ID)]
    pub permission_program: UncheckedAccount<'info>,
    /// CHECK: vault
    #[account(mut, address = EPHEMERAL_VAULT_ID)]
    pub ephemeral_vault: UncheckedAccount<'info>,
    /// CHECK: magic program
    #[account(address = MAGIC_PROGRAM_ID)]
    pub magic_program: UncheckedAccount<'info>,
}

#[derive(Accounts)]
pub struct ScheduleTick<'info> {
    /// CHECK: magic program
    #[account(address = MAGIC_PROGRAM_ID)]
    pub magic_program: UncheckedAccount<'info>,
    #[account(mut)]
    pub payer: Signer<'info>,
    /// CHECK: world (unchecked to avoid stale re-serialization after CPI)
    #[account(mut)]
    pub world: UncheckedAccount<'info>,
    /// CHECK: this program
    pub program: UncheckedAccount<'info>,
}

#[commit]
#[derive(Accounts)]
pub struct CommitBag<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    #[account(mut)]
    pub bag: Account<'info, Bag>,
}

#[error_code]
pub enum SpikeError {
    #[msg("input counter not increasing (replay)")]
    Replay,
    #[msg("signer does not own this player")]
    NotOwner,
}
