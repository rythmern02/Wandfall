use crate::state::*;
use anchor_lang::prelude::*;
use anchor_spl::associated_token::AssociatedToken;
use anchor_spl::token::{Mint, Token, TokenAccount};
use dead_drop_vault::program::DeadDropVault;
use ephemeral_rollups_sdk::access_control::structs::PERMISSION_SEED;
use ephemeral_rollups_sdk::anchor::{commit, delegate, vrf_callback};
use ephemeral_rollups_sdk::consts::{MAGIC_ACCOUNT_VAULT_ID, MAGIC_PROGRAM_ID, PERMISSION_PROGRAM_ID};
use session_keys::{Session, SessionTokenV2};

pub const SLOT_HASHES: Pubkey = pubkey!("SysvarS1otHashes111111111111111111111111111");
/// Computed at compile time. The SDK macro's default derives it at runtime and runs out of compute.
pub const SCOPED_VRF_IDENTITY: Pubkey =
    Pubkey::new_from_array(ephemeral_rollups_sdk::vrf::consts::scoped_vrf_identity_const(&crate::ID).0);

// ------------------------------------------------------------------ config

#[derive(Accounts)]
pub struct InitConfig<'info> {
    #[account(mut)]
    pub admin: Signer<'info>,
    #[account(init, payer = admin, space = 8 + Config::INIT_SPACE, seeds = [CONFIG_SEED], bump)]
    pub config: Box<Account<'info, Config>>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct UpdateConfig<'info> {
    pub admin: Signer<'info>,
    #[account(mut, seeds = [CONFIG_SEED], bump = config.bump, has_one = admin)]
    pub config: Box<Account<'info, Config>>,
}

// ------------------------------------------------------------------ lobby (Solana)

#[derive(Accounts)]
#[instruction(raid_id: u64)]
pub struct CreateRaid<'info> {
    #[account(mut)]
    pub host: Signer<'info>,
    #[account(mut, seeds = [CONFIG_SEED], bump = config.bump)]
    pub config: Box<Account<'info, Config>>,
    #[account(init, payer = host, space = 8 + Raid::INIT_SPACE, seeds = [RAID_SEED, &raid_id.to_le_bytes()], bump)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(init, payer = host, space = 8 + RaidLog::INIT_SPACE, seeds = [LOG_SEED, raid.key().as_ref()], bump)]
    pub raid_log: Box<Account<'info, RaidLog>>,
    #[account(init, payer = host, space = 8 + RaidSecret::INIT_SPACE, seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: Box<Account<'info, RaidSecret>>,
    /// CHECK: game's vault authority PDA
    #[account(seeds = [VAULT_AUTH_SEED], bump)]
    pub vault_authority: UncheckedAccount<'info>,
    /// CHECK: vault state
    pub vault_state: UncheckedAccount<'info>,
    /// CHECK: created by the vault program
    #[account(mut)]
    pub pot: UncheckedAccount<'info>,
    /// CHECK: created/checked by the vault program
    #[account(mut)]
    pub rollover: UncheckedAccount<'info>,
    pub vault_program: Program<'info, DeadDropVault>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct JoinRaid<'info> {
    /// The player's wallet (or a bot key in Free Play).
    #[account(mut)]
    pub owner: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(seeds = [CONFIG_SEED], bump = config.bump)]
    pub config: Box<Account<'info, Config>>,
    #[account(init, payer = owner, space = 8 + PlayerState::INIT_SPACE, seeds = [PLAYER_SEED, raid.key().as_ref(), owner.key().as_ref()], bump)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(init, payer = owner, space = 8 + Bag::INIT_SPACE, seeds = [BAG_SEED, raid.key().as_ref(), owner.key().as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[account(init, payer = owner, space = 8 + Pouch::INIT_SPACE, seeds = [POUCH_SEED, raid.key().as_ref(), owner.key().as_ref(), &[0]], bump)]
    pub pouch0: Box<Account<'info, Pouch>>,
    #[account(init, payer = owner, space = 8 + Pouch::INIT_SPACE, seeds = [POUCH_SEED, raid.key().as_ref(), owner.key().as_ref(), &[1]], bump)]
    pub pouch1: Box<Account<'info, Pouch>>,
    pub system_program: Program<'info, System>,
    // Entry fee (only when raid.entry_fee > 0)
    /// CHECK: game's vault authority PDA
    #[account(seeds = [VAULT_AUTH_SEED], bump)]
    pub vault_authority: Option<UncheckedAccount<'info>>,
    /// CHECK: vault state
    pub vault_state: Option<UncheckedAccount<'info>>,
    /// CHECK: raid pot
    #[account(mut)]
    pub pot: Option<UncheckedAccount<'info>>,
    #[account(mut)]
    pub owner_ata: Option<Account<'info, TokenAccount>>,
    /// CHECK: vault token account
    #[account(mut)]
    pub vault_tokens: Option<UncheckedAccount<'info>>,
    pub token_program: Option<Program<'info, Token>>,
    pub vault_program: Option<Program<'info, DeadDropVault>>,
}

#[derive(Accounts)]
pub struct LeaveLobby<'info> {
    #[account(mut)]
    pub owner: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, close = owner, seeds = [PLAYER_SEED, raid.key().as_ref(), owner.key().as_ref()], bump)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, close = owner, seeds = [BAG_SEED, raid.key().as_ref(), owner.key().as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[account(mut, close = owner, seeds = [POUCH_SEED, raid.key().as_ref(), owner.key().as_ref(), &[0]], bump)]
    pub pouch0: Box<Account<'info, Pouch>>,
    #[account(mut, close = owner, seeds = [POUCH_SEED, raid.key().as_ref(), owner.key().as_ref(), &[1]], bump)]
    pub pouch1: Box<Account<'info, Pouch>>,
    /// CHECK: game's vault authority PDA
    #[account(seeds = [VAULT_AUTH_SEED], bump)]
    pub vault_authority: Option<UncheckedAccount<'info>>,
    /// CHECK: vault state
    pub vault_state: Option<UncheckedAccount<'info>>,
    /// CHECK: raid pot
    #[account(mut)]
    pub pot: Option<UncheckedAccount<'info>>,
    #[account(mut)]
    pub owner_ata: Option<Account<'info, TokenAccount>>,
    /// CHECK: vault token account
    #[account(mut)]
    pub vault_tokens: Option<UncheckedAccount<'info>>,
    pub token_program: Option<Program<'info, Token>>,
    pub vault_program: Option<Program<'info, DeadDropVault>>,
}

#[derive(Accounts)]
pub struct RaidOnly<'info> {
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
}


#[vrf_callback]
#[derive(Accounts)]
pub struct VrfRaidCallback<'info> {
    #[account(address = SCOPED_VRF_IDENTITY)]
    pub vrf_program_identity: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
}

// ------------------------------------------------------------------ delegation (Solana -> TEE)

#[delegate]
#[derive(Accounts)]
pub struct DelegatePlayer<'info> {
    pub payer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(seeds = [CONFIG_SEED], bump = config.bump)]
    pub config: Box<Account<'info, Config>>,
    /// CHECK: player wallet (PDA seed)
    pub owner: UncheckedAccount<'info>,
    /// CHECK: PlayerState PDA
    #[account(mut, del, seeds = [PLAYER_SEED, raid.key().as_ref(), owner.key().as_ref()], bump)]
    pub player: UncheckedAccount<'info>,
    /// CHECK: Bag PDA
    #[account(mut, del, seeds = [BAG_SEED, raid.key().as_ref(), owner.key().as_ref()], bump)]
    pub bag: UncheckedAccount<'info>,
    /// CHECK: Pouch PDA
    #[account(mut, del, seeds = [POUCH_SEED, raid.key().as_ref(), owner.key().as_ref(), &[0]], bump)]
    pub pouch0: UncheckedAccount<'info>,
    /// CHECK: Pouch PDA
    #[account(mut, del, seeds = [POUCH_SEED, raid.key().as_ref(), owner.key().as_ref(), &[1]], bump)]
    pub pouch1: UncheckedAccount<'info>,
    /// CHECK: must equal config.tee_validator
    pub validator: UncheckedAccount<'info>,
}

#[delegate]
#[derive(Accounts)]
pub struct DelegateRaid<'info> {
    pub payer: Signer<'info>,
    #[account(seeds = [CONFIG_SEED], bump = config.bump)]
    pub config: Box<Account<'info, Config>>,
    /// CHECK: Raid PDA (checked against seeds; state checked in handler)
    #[account(mut, del)]
    pub raid: UncheckedAccount<'info>,
    /// CHECK: RaidLog PDA
    #[account(mut, del, seeds = [LOG_SEED, raid.key().as_ref()], bump)]
    pub raid_log: UncheckedAccount<'info>,
    /// CHECK: RaidSecret PDA
    #[account(mut, del, seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: UncheckedAccount<'info>,
    /// CHECK: must equal config.tee_validator
    pub validator: UncheckedAccount<'info>,
}

// ------------------------------------------------------------------ private setup (TEE)

#[derive(Accounts)]
pub struct SetupPrivacy<'info> {
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[account(mut, seeds = [POUCH_SEED, raid.key().as_ref(), player.owner.as_ref(), &[0]], bump)]
    pub pouch0: Box<Account<'info, Pouch>>,
    #[account(mut, seeds = [POUCH_SEED, raid.key().as_ref(), player.owner.as_ref(), &[1]], bump)]
    pub pouch1: Box<Account<'info, Pouch>>,
    /// CHECK: permission PDA for the bag
    #[account(mut, seeds = [PERMISSION_SEED, bag.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub bag_permission: UncheckedAccount<'info>,
    /// CHECK: permission PDA for pouch 0
    #[account(mut, seeds = [PERMISSION_SEED, pouch0.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub pouch0_permission: UncheckedAccount<'info>,
    /// CHECK: permission PDA for pouch 1
    #[account(mut, seeds = [PERMISSION_SEED, pouch1.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub pouch1_permission: UncheckedAccount<'info>,
    /// CHECK: permission program
    #[account(address = PERMISSION_PROGRAM_ID)]
    pub permission_program: UncheckedAccount<'info>,
    /// CHECK: ephemeral vault
    #[account(mut, address = MAGIC_ACCOUNT_VAULT_ID)]
    pub ephemeral_vault: UncheckedAccount<'info>,
    /// CHECK: magic program
    #[account(address = MAGIC_PROGRAM_ID)]
    pub magic_program: UncheckedAccount<'info>,
}

#[derive(Accounts)]
pub struct SetupSecretPrivacy<'info> {
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: Box<Account<'info, RaidSecret>>,
    /// CHECK: permission PDA
    #[account(mut, seeds = [PERMISSION_SEED, secret.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub permission: UncheckedAccount<'info>,
    /// CHECK: permission program
    #[account(address = PERMISSION_PROGRAM_ID)]
    pub permission_program: UncheckedAccount<'info>,
    /// CHECK: ephemeral vault
    #[account(mut, address = MAGIC_ACCOUNT_VAULT_ID)]
    pub ephemeral_vault: UncheckedAccount<'info>,
    /// CHECK: magic program
    #[account(address = MAGIC_PROGRAM_ID)]
    pub magic_program: UncheckedAccount<'info>,
}


#[vrf_callback]
#[derive(Accounts)]
pub struct VrfLootCallback<'info> {
    #[account(address = SCOPED_VRF_IDENTITY)]
    pub vrf_program_identity: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: Box<Account<'info, RaidSecret>>,
}

#[derive(Accounts)]
pub struct ScheduleTick<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    /// CHECK: magic program
    #[account(address = MAGIC_PROGRAM_ID)]
    pub magic_program: UncheckedAccount<'info>,
    pub raid: Box<Account<'info, Raid>>,
    /// CHECK: raid log PDA
    #[account(mut, seeds = [LOG_SEED, raid.key().as_ref()], bump)]
    pub raid_log: UncheckedAccount<'info>,
}

#[derive(Accounts)]
pub struct Tick<'info> {
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, seeds = [LOG_SEED, raid.key().as_ref()], bump)]
    pub raid_log: Box<Account<'info, RaidLog>>,
}

// ------------------------------------------------------------------ in-raid actions (TEE, session key)

#[derive(Accounts, Session)]
pub struct Act<'info> {
    pub signer: Signer<'info>,
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts, Session)]
pub struct ActRaidMut<'info> {
    pub signer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts, Session)]
pub struct Fire<'info> {
    pub signer: Signer<'info>,
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, seeds = [LOG_SEED, raid.key().as_ref()], bump)]
    pub raid_log: Box<Account<'info, RaidLog>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, has_one = raid)]
    pub target: Option<Box<Account<'info, PlayerState>>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts, Session)]
pub struct BagAct<'info> {
    pub signer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts, Session)]
pub struct FinishOpen<'info> {
    pub signer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: Box<Account<'info, RaidSecret>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    /// Overflow pouch (one of the player's own two), only needed when the bag is full.
    #[account(mut, has_one = raid)]
    pub pouch: Option<Box<Account<'info, Pouch>>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts, Session)]
pub struct PouchAct<'info> {
    pub signer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[account(mut, has_one = raid)]
    pub pouch: Box<Account<'info, Pouch>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[derive(Accounts, Session)]
pub struct PickupBody<'info> {
    pub signer: Signer<'info>,
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[account(mut, has_one = raid)]
    pub victim: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), victim.owner.as_ref()], bump)]
    pub victim_bag: Box<Account<'info, Bag>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

#[commit]
#[derive(Accounts, Session)]
pub struct Extract<'info> {
    #[account(mut)]
    pub signer: Signer<'info>,
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[session(signer = signer, authority = player.owner.key())]
    pub session_token: Option<Account<'info, SessionTokenV2>>,
}

// ------------------------------------------------------------------ end (TEE -> Solana)

#[commit]
#[derive(Accounts)]
pub struct EndRaidPlayer<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(mut, seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    #[account(mut, seeds = [POUCH_SEED, raid.key().as_ref(), player.owner.as_ref(), &[0]], bump)]
    pub pouch0: Box<Account<'info, Pouch>>,
    #[account(mut, seeds = [POUCH_SEED, raid.key().as_ref(), player.owner.as_ref(), &[1]], bump)]
    pub pouch1: Box<Account<'info, Pouch>>,
    /// CHECK: permission PDA
    #[account(mut, seeds = [PERMISSION_SEED, bag.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub bag_permission: UncheckedAccount<'info>,
    /// CHECK: permission PDA
    #[account(mut, seeds = [PERMISSION_SEED, pouch0.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub pouch0_permission: UncheckedAccount<'info>,
    /// CHECK: permission PDA
    #[account(mut, seeds = [PERMISSION_SEED, pouch1.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub pouch1_permission: UncheckedAccount<'info>,
    /// CHECK: permission program
    #[account(address = PERMISSION_PROGRAM_ID)]
    pub permission_program: UncheckedAccount<'info>,
    /// CHECK: ephemeral vault
    #[account(mut, address = MAGIC_ACCOUNT_VAULT_ID)]
    pub ephemeral_vault: UncheckedAccount<'info>,
}

#[commit]
#[derive(Accounts)]
pub struct EndRaid<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, seeds = [LOG_SEED, raid.key().as_ref()], bump)]
    pub raid_log: Box<Account<'info, RaidLog>>,
    #[account(mut, seeds = [SECRET_SEED, raid.key().as_ref()], bump)]
    pub secret: Box<Account<'info, RaidSecret>>,
    /// CHECK: permission PDA
    #[account(mut, seeds = [PERMISSION_SEED, secret.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub secret_permission: UncheckedAccount<'info>,
    /// CHECK: permission program
    #[account(address = PERMISSION_PROGRAM_ID)]
    pub permission_program: UncheckedAccount<'info>,
    /// CHECK: ephemeral vault
    #[account(mut, address = MAGIC_ACCOUNT_VAULT_ID)]
    pub ephemeral_vault: UncheckedAccount<'info>,
}

// ------------------------------------------------------------------ settle (Solana)

#[derive(Accounts)]
pub struct SettlePlayer<'info> {
    #[account(mut)]
    pub payer: Signer<'info>,
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    #[account(mut, has_one = raid)]
    pub player: Box<Account<'info, PlayerState>>,
    #[account(seeds = [BAG_SEED, raid.key().as_ref(), player.owner.as_ref()], bump)]
    pub bag: Box<Account<'info, Bag>>,
    /// CHECK: payout wallet (PlayerState.owner)
    #[account(address = player.owner)]
    pub owner: UncheckedAccount<'info>,
    pub mint: Box<Account<'info, Mint>>,
    #[account(init_if_needed, payer = payer, associated_token::mint = mint, associated_token::authority = owner)]
    pub owner_ata: Box<Account<'info, TokenAccount>>,
    /// CHECK: game's vault authority PDA
    #[account(seeds = [VAULT_AUTH_SEED], bump)]
    pub vault_authority: UncheckedAccount<'info>,
    /// CHECK: vault state
    pub vault_state: UncheckedAccount<'info>,
    /// CHECK: raid pot
    #[account(mut)]
    pub pot: UncheckedAccount<'info>,
    /// CHECK: vault token account
    #[account(mut)]
    pub vault_tokens: UncheckedAccount<'info>,
    pub vault_program: Program<'info, DeadDropVault>,
    pub token_program: Program<'info, Token>,
    pub associated_token_program: Program<'info, AssociatedToken>,
    pub system_program: Program<'info, System>,
}

#[derive(Accounts)]
pub struct FinalizeRaid<'info> {
    #[account(mut)]
    pub raid: Box<Account<'info, Raid>>,
    /// CHECK: game's vault authority PDA
    #[account(seeds = [VAULT_AUTH_SEED], bump)]
    pub vault_authority: UncheckedAccount<'info>,
    /// CHECK: vault state
    pub vault_state: UncheckedAccount<'info>,
    /// CHECK: raid pot
    #[account(mut)]
    pub pot: UncheckedAccount<'info>,
    /// CHECK: rollover for the raid's level
    #[account(mut)]
    pub rollover: UncheckedAccount<'info>,
    pub vault_program: Program<'info, DeadDropVault>,
}
