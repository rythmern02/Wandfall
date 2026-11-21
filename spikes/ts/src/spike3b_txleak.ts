import * as c from "./common";
(async () => {
  const sig = process.argv[2];
  for (const [name, k] of [["owner1", c.loadOrCreateKey("client-1")], ["outsider", c.loadOrCreateKey("client-7")]] as const) {
    const conn = await c.teeConnection(k);
    const t = await conn.getTransaction(sig, { maxSupportedTransactionVersion: 0 });
    const m: any = t?.transaction.message;
    const ixs = m?.compiledInstructions || m?.instructions;
    console.log(name, JSON.stringify({ keys: m?.staticAccountKeys?.length ?? m?.accountKeys?.length, ixData: ixs?.map((i: any) => Buffer.from(i.data instanceof Uint8Array ? i.data : require("bs58").decode(i.data)).toString("hex")), logs: t?.meta?.logMessages, pre: t?.meta?.preBalances?.length }));
  }
  process.exit(0);
})();
