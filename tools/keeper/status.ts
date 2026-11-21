// Prints vault state and (if deployed) game config.
import { DeadDrop, loadKeypair, pdas, GAME_ID } from "../sdk";
(async () => {
  const dd = new DeadDrop(loadKeypair());
  const v = await dd.base.getAccountInfo(pdas.vaultState());
  if (v) { const s: any = dd.vault.coder.accounts.decode("vaultState", v.data); console.log("vault", { reserve: s.reserve.toString(), house: s.house.toString(), season: s.season.toString(), mint: s.mint.toBase58(), gameAuthority: s.gameAuthority.toBase58() }); }
  const tok = await dd.base.getTokenAccountBalance(pdas.vaultTokens()).catch(() => null);
  console.log("vault token balance", tok?.value.uiAmountString);
  console.log("game program deployed:", !!(await dd.base.getAccountInfo(GAME_ID)));
  const c = await dd.base.getAccountInfo(pdas.config());
  if (c) { const s: any = dd.game.coder.accounts.decode("config", c.data); console.log("config", { raidsCreated: s.raidsCreated.toString(), tee: s.teeValidator.toBase58(), version: s.version }); }
})();
