using System.Collections.Generic;
using DeadDrop.Chain;
using UnityEngine;

namespace DeadDrop.Gameplay
{
    // Phase 3 glue between the raid client and RaidFeel: kill-cam targets, footsteps, extraction rings,
    // Collector lock-on haptics and the results / raid-again flow.
    public sealed partial class RaidClient
    {
        RaidFeel feel;
        readonly Dictionary<int, string> keyOfIndex = new();
        readonly Dictionary<string, byte[]> remoteStates = new();
        CollectorPhase lastPhase;
        bool resultsShown;

        int MyIndex => casterState != null ? casterState[Layout.PlayerIndex] : -1;

        string WardenName(int index) => index == MyIndex ? "YOU" : $"WARDEN {index + 1}";

        System.Func<Vector3?> Locate(int index) => () =>
            keyOfIndex.TryGetValue(index, out var key) && remotes.TryGetValue(key, out var actor) ? actor.Position : (Vector3?)null;

        Vector3? CollectorWorld() => hazards.Awake ? WarehouseMap.World(hazards.Collector) : (Vector3?)null;

        void FeelLocal(byte[] state) => feel.ObserveLocal(state, Locate, CollectorWorld, local.Position, WardenName);

        void FeelRemote(string key, byte[] state, Vector2Int point)
        {
            keyOfIndex[state[Layout.PlayerIndex]] = key;
            remoteStates[key] = state;
            feel.ObserveRemote(key, state, WarehouseMap.World(point), MyIndex);
        }

        void FeelHazards()
        {
            if (raidState == null || casterState == null) { feel.LockedOn = false; return; }
            bool targeted = alive && hazards.Awake && hazards.Target == casterState[Layout.PlayerIndex];
            var phase = targeted ? hazards.Phase : CollectorPhase.Idle;
            if (phase == CollectorPhase.LockOn && lastPhase != CollectorPhase.LockOn) feel.OnLockOn();
            if (phase == CollectorPhase.Lunge && lastPhase != CollectorPhase.Lunge) feel.OnLunge();
            lastPhase = phase;
            feel.LockedOn = phase == CollectorPhase.LockOn || phase == CollectorPhase.Lunge;
        }

        /// Footsteps, extraction rings, shake/kill-cam, and results once the kill-cam ends.
        void FeelFrame(bool sprintInput, float dt, double now)
        {
            if (local != null && alive) feel.Step("local", local.Position, sprintInput && partial.sqrMagnitude > 1, true);
            if (live)
            {
                int extractTicks = raidState != null ? raidState[Layout.RaidRules + Layout.RuleExtractTicks] : 100;
                foreach (var pair in remotes)
                {
                    if (!remoteStates.TryGetValue(pair.Key, out var s) || !pair.Value.Active) { feel.ExtractRing(pair.Key, Vector3.zero, 0); continue; }
                    feel.Step(pair.Key, pair.Value.Position, s[Layout.PlayerSprinting] != 0, false);
                    feel.ExtractRing(pair.Key, pair.Value.Position, ExtractProgress(s, extractTicks));
                }
                if (casterState != null)
                    feel.ExtractRing("local", local.Position, alive ? ExtractProgress(casterState, extractTicks) : 0);
            }
            feel.Apply(pivot, dt, now);
            if (live && casterState != null && !alive && !resultsShown && !spectating && !feel.KillcamActive(now))
            {
                // PRD F5: kill-cam, then the Warden becomes a spectator (extracted Wardens see results first).
                if (extracted) ShowResults();
                else StartSpectating(overviewFirst: false);
            }
        }

        float ExtractProgress(byte[] state, int extractTicks)
        {
            if (state[Layout.PlayerStatus] != 0 || state[Layout.PlayerExtractExit] == 255 || net == null) return 0;
            uint start = Layout.U32(state, Layout.PlayerExtractStart);
            if (start == 0 || net.Tick < start) return 0;
            return (net.Tick - start) / (float)Mathf.Max(1, extractTicks);
        }

        void ShowResults(bool final = false)
        {
            if (resultsShown && !final) return;
            if (casterState == null)
            {
                if (watching) ShowWatcherResults(final);
                return;
            }
            resultsShown = true;
            int status = casterState[Layout.PlayerStatus];
            double ms = raidState != null ? Layout.U16(raidState, Layout.RaidRules + Layout.RuleTickMs) : 50;
            uint aliveTicks = status == 1 ? Layout.U32(casterState, Layout.PlayerDeathTick) : net?.Tick ?? 0;
            string extractedWith = "NOTHING";
            if (status == 2)
            {
                ulong value = 0;
                if (bagState != null)
                    for (int slot = 0; slot < Layout.BagSlots; slot++)
                    {
                        int o = Layout.BagItems + slot * Layout.ItemSize;
                        if (bagState[o] == 1) value += Layout.U64(bagState, o + 2);
                    }
                bool points = raidState != null && raidState[Layout.RaidPointsMode] != 0;
                extractedWith = value == 0 ? "AN EMPTY BAG"
                    : points ? $"{value} POINTS" : $"{value / 1_000_000.0:0.###} TEST TOKENS  (PAID AT SETTLEMENT)";
            }
            int cause = casterState[Layout.PlayerDeathCause];
            feel.ShowResults(new RaidFeel.Results
            {
                Outcome = status == 2 ? "EXTRACTED" : status == 1 ? "WARDEN DOWN" : "RAID OVER",
                Detail = status == 2 ? "You made it out of Moonroot Grove."
                    : status == 1 ? cause switch { 1 => "Another Warden got you.", 2 => "The storm closed in.", 3 => "The Collector caught you.", _ => "" }
                    : "You were still inside when the raid ended.",
                SecondsAlive = (float)(aliveTicks * ms / 1000),
                Kills = casterState[Layout.PlayerKills],
                Crates = casterState[Layout.PlayerCratesOpened],
                Extracted = extractedWith,
                RecordUrl = net != null ? $"https://explorer.solana.com/address/{net.RaidAddress}?cluster=devnet" : null,
                CanSpectate = live && !final,
            });
        }

        /// Results screen → straight back into the next Free Play lobby (one more wallet approval).
        void RaidAgain()
        {
            bool watchNext = watching;
            net?.Dispose();
            net = null;
            foreach (var actor in remotes.Values) actor.Show(false);
            remotes.Clear();
            remoteStates.Clear();
            keyOfIndex.Clear();
            feel.Reset();
            resultsShown = false;
            waiting = live = alive = extracted = false;
            casterState = raidState = null;
            bagState = null;
            pending.Clear();
            ClearRaidItems();
            hazardEffects.Hide();
            overlay.SetRaidReadout(false);
            overlay.SetPlaying(false);
            overlay.SetBusy(false);
            position = map.PreviewSpawn;
            EndSpectatorView();
            watching = false;
            local.Show(true);
            PlaceLocal(position, true);
            JoinRaid(null, watchNext);
        }
    }
}
