# Phase 0 spikes (throwaway)

Tiny program `dd_spike` (devnet `FESAohNxgR6CkdhoDRj5pSpwAAMe52NQAEPZbMm3K5za`) plus TS scripts in `ts/src`.
Results are in `results/`; write-up is in `../docs/spikes.md`. Nothing here ships.

```bash
cd ts && yarn
TARGET=er|tee CLIENTS=8 RATE=20 SECONDS=20 npx tsx src/spike1_throughput.ts
TARGET=er|tee INTERVAL=50 SECONDS=10 npx tsx src/spike2_crank.ts
npx tsx src/spike3_private.ts
npx tsx src/spike5_session.ts
```
Uses `~/.config/solana/civitas-deployer.json` as devnet payer unless `PAYER_KEYPAIR` is set. Test keys go to `ts/.keys/` (gitignored).
