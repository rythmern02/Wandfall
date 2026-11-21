//! Spike 6: can a program on the TEE rollup request MagicBlock VRF and have the callback write
//! into a private account? (Crate contents must be drawn privately inside the rollup.)
use anchor_lang::prelude::*;
use ephemeral_rollups_sdk::access_control::{
    instructions::CreateEphemeralPermissionCpi,
    structs::{EphemeralMembersArgs, EphemeralPermission, Member, PERMISSION_SEED, TX_LOGS_FLAG, TX_MESSAGE_FLAG, TX_BALANCES_FLAG},
};
use ephemeral_rollups_sdk::anchor::{delegate, ephemeral, vrf, vrf_callback};
use ephemeral_rollups_sdk::consts::{MAGIC_ACCOUNT_VAULT_ID, MAGIC_PROGRAM_ID, PERMISSION_PROGRAM_ID};
use ephemeral_rollups_sdk::cpi::DelegateConfig;
use ephemeral_rollups_sdk::vrf::{instructions::{create_request_randomness_ix_const, RequestRandomnessParams}, consts::program_identity_pubkey, types::SerializableAccountMeta};

declare_id!("3t3JnQ9VNip1eb9gacRJjLGNVtxmwDG48sLr1TGKuBQW");
pub const SECRET: &[u8] = b"secret";
const PROGRAM_IDENTITY: Pubkey = program_identity_pubkey(&crate::ID);
/// Computed at compile time: the macro's default does the PDA derivation at runtime and blows the CU budget.
const SCOPED_VRF_IDENTITY: Pubkey = Pubkey::new_from_array(ephemeral_rollups_sdk::vrf::consts::scoped_vrf_identity_const(&crate::ID).0);

#[ephemeral]
#[program]
pub mod dd_vrf_spike {
    use super::*;
    pub fn init_secret(ctx: Context<InitSecret>, id: u64) -> Result<()> {
        anchor_lang::system_program::transfer(
            CpiContext::new(ctx.accounts.system_program.key(), anchor_lang::system_program::Transfer {
                from: ctx.accounts.payer.to_account_info(), to: ctx.accounts.secret.to_account_info() }),
            ephemeral_rollups_sdk::ephemeral_accounts::rent(EphemeralPermission::size_of(1) as u32),
        )?;
        let s = &mut ctx.accounts.secret;
        s.id = id; s.reader = ctx.accounts.payer.key(); s.filled = 0; s.seed = [0; 32];
        Ok(())
    }
    pub fn delegate_secret(ctx: Context<DelegateSecret>, id: u64) -> Result<()> {
        let validator = ctx.remaining_accounts.first().map(|a| a.key());
        ctx.accounts.delegate_secret(&ctx.accounts.payer, &[SECRET, &id.to_le_bytes()], DelegateConfig { validator, ..Default::default() })?;
        Ok(())
    }
    pub fn make_private(ctx: Context<MakePrivate>) -> Result<()> {
        let id = ctx.accounts.secret.id.to_le_bytes();
        let seeds: &[&[u8]] = &[SECRET, &id, &[ctx.bumps.secret]];
        CreateEphemeralPermissionCpi {
            payer: ctx.accounts.secret.to_account_info(),
            permissioned_account: ctx.accounts.secret.to_account_info(),
            permission: ctx.accounts.permission.to_account_info(),
            vault: ctx.accounts.ephemeral_vault.to_account_info(),
            magic_program: ctx.accounts.magic_program.to_account_info(),
            permission_program: ctx.accounts.permission_program.to_account_info(),
            args: EphemeralMembersArgs { is_private: true, members: vec![Member { flags: TX_LOGS_FLAG | TX_MESSAGE_FLAG | TX_BALANCES_FLAG, pubkey: ctx.accounts.secret.reader }] },
        }.invoke_signed(&[seeds])?;
        Ok(())
    }
    pub fn request(ctx: Context<Request>, client_seed: u8) -> Result<()> {
        let ix = create_request_randomness_ix_const(RequestRandomnessParams {
            payer: ctx.accounts.payer.key(),
            oracle_queue: ctx.accounts.oracle_queue.key(),
            callback_program_id: ID,
            callback_discriminator: instruction::Callback::DISCRIMINATOR.to_vec(),
            caller_seed: [client_seed; 32],
            accounts_metas: Some(vec![SerializableAccountMeta { pubkey: ctx.accounts.secret.key(), is_signer: false, is_writable: true }]),
            ..Default::default()
        }, PROGRAM_IDENTITY);
        ctx.accounts.invoke_signed_vrf(&ctx.accounts.payer.to_account_info(), &ix)?;
        Ok(())
    }
    pub fn callback(ctx: Context<Callback>, randomness: [u8; 32]) -> Result<()> {
        let s = &mut ctx.accounts.secret;
        s.seed = randomness; s.filled += 1;
        Ok(())
    }
}

#[account]
pub struct Secret { pub id: u64, pub reader: Pubkey, pub filled: u8, pub seed: [u8; 32] }

#[derive(Accounts)]
#[instruction(id: u64)]
pub struct InitSecret<'info> {
    #[account(init, payer = payer, space = 8 + 8 + 32 + 1 + 32, seeds = [SECRET, &id.to_le_bytes()], bump)]
    pub secret: Account<'info, Secret>,
    #[account(mut)] pub payer: Signer<'info>,
    pub system_program: Program<'info, System>,
}
#[delegate]
#[derive(Accounts)]
#[instruction(id: u64)]
pub struct DelegateSecret<'info> {
    pub payer: Signer<'info>,
    /// CHECK: pda
    #[account(mut, del, seeds = [SECRET, &id.to_le_bytes()], bump)]
    pub secret: UncheckedAccount<'info>,
}
#[derive(Accounts)]
pub struct MakePrivate<'info> {
    #[account(mut, seeds = [SECRET, &secret.id.to_le_bytes()], bump)]
    pub secret: Account<'info, Secret>,
    /// CHECK: permission pda
    #[account(mut, seeds = [PERMISSION_SEED, secret.key().as_ref()], bump, seeds::program = PERMISSION_PROGRAM_ID)]
    pub permission: UncheckedAccount<'info>,
    /// CHECK: program
    #[account(address = PERMISSION_PROGRAM_ID)] pub permission_program: UncheckedAccount<'info>,
    /// CHECK: vault
    #[account(mut, address = MAGIC_ACCOUNT_VAULT_ID)] pub ephemeral_vault: UncheckedAccount<'info>,
    /// CHECK: program
    #[account(address = MAGIC_PROGRAM_ID)] pub magic_program: UncheckedAccount<'info>,
}
#[vrf]
#[derive(Accounts)]
pub struct Request<'info> {
    #[account(mut)] pub payer: Signer<'info>,
    pub secret: Account<'info, Secret>,
    /// CHECK: oracle queue
    #[account(mut)] pub oracle_queue: UncheckedAccount<'info>,
    /// CHECK: slot hashes sysvar (declared here because the macro's default path no longer exists)
    #[account(address = pubkey!("SysvarS1otHashes111111111111111111111111111"))]
    pub slot_hashes: UncheckedAccount<'info>,
}
#[vrf_callback]
#[derive(Accounts)]
pub struct Callback<'info> {
    #[account(address = SCOPED_VRF_IDENTITY)]
    pub vrf_program_identity: Signer<'info>,
    #[account(mut)] pub secret: Account<'info, Secret>,
}
