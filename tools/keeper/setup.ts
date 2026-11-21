// One-time devnet setup: vault (test mint + faucet), game config (PRD defaults), Free Play reserve.
// Usage: npx tsx keeper/setup.ts [--vault-only]
import { DeadDrop, loadKeypair, pdas } from "../sdk";
(async () => {
  const dd = new DeadDrop(loadKeypair());
  if (process.argv.includes("--vault-only")) {
    const BN = require("bn.js");
    if (!(await dd.base.getAccountInfo(pdas.vaultState()))) {
      await dd.sendBase([await dd.vault.methods.initVault(pdas.vaultAuthority(), new BN("1000000000"), new BN(60))
        .accountsPartial({ admin: dd.payer.publicKey, state: pdas.vaultState(), mint: pdas.mint(), vaultTokens: pdas.vaultTokens() }).instruction()], [dd.payer], "init_vault");
    }
  } else {
    await dd.setup();
  }
  await dd.fundReserve(1_000_000_000n); // 1,000 test tokens -> 10 Free Play raids at 100 each
  const st: any = dd.vault.coder.accounts.decode("vaultState", (await dd.base.getAccountInfo(pdas.vaultState()))!.data);
  console.log(JSON.stringify({ vaultState: pdas.vaultState().toBase58(), mint: pdas.mint().toBase58(), reserve: st.reserve.toString(), gameAuthority: st.gameAuthority.toBase58() }, null, 2));
})().catch((e) => { console.error(e); process.exit(1); });
