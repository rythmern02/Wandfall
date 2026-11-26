using System;
using System.Collections.Generic;
using System.Linq;
using DeadDrop.Chain;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadDrop.Gameplay
{
    // Phase 4: lobbies by code, launch links, and spectating (after death, and WATCH RAID / big screen).
    // Spectators only read public accounts, so bags stay hidden (PRD F12, F18).
    public sealed partial class RaidClient
    {
        bool spectating, watching, overview;
        int followIndex = -1;
        float spectateYaw;
        List<Renderer> canopy;
        bool canopyHidden, fogWasOn = true;
        Actor plateHidden;

        /// The overview looks down through the forest roof: hide the crowns while it's active.
        void ShowCanopy(bool show)
        {
            if (show != canopyHidden) return;
            // Everything that sits wholly above head height (tree crowns, canopy, the hollow's roof).
            canopy ??= FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                .Where(r => r.enabled && r.bounds.min.y > 3.5f && r.GetComponentInParent<Canvas>() == null)
                .Cast<Renderer>().ToList();
            foreach (var r in canopy) if (r) r.enabled = show;
            canopyHidden = !show;
            // The night fog is tuned for the shoulder camera; from above it flattens the whole grove.
            if (!show) { fogWasOn = RenderSettings.fog; RenderSettings.fog = false; }
            else RenderSettings.fog = fogWasOn;
        }

        void ShowPlate(Actor target)
        {
            if (plateHidden == target) return;
            plateHidden?.ShowLabel(true);
            target?.ShowLabel(false);
            plateHidden = target;
        }

        // ------------------------------------------------------------------ lobby

        void JoinCode(string code)
        {
            if (!ulong.TryParse(code, out var id))
            {
                overlay.SetStatus("ENTER THE RAID CODE FROM THE HOST");
                return;
            }
            JoinRaid(id, false);
        }

        void WatchCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) JoinRaid(null, true);
            else if (ulong.TryParse(code, out var id)) JoinRaid(id, true);
            else overlay.SetStatus("ENTER A VALID RAID CODE, OR CLEAR IT TO WATCH THE LATEST RAID");
        }

        void OnLobbyClosed(string message)
        {
            RaidAgainCleanup();
            overlay.SetStatus(message);
        }

        void OnLobby(int joined, int seats, bool privateLobby)
        {
            if (live) return;
            if (joined < 0)
            {
                overlay.SetLobbyInfo("Starting the raid on the Private Ephemeral Rollup…");
                return;
            }
            string fill = privateLobby ? "The host starts the raid." : "Bots fill empty seats 15 s after the first Warden joins.";
            overlay.SetLobbyInfo($"{(privateLobby ? "PRIVATE LOBBY" : "FREE PLAY")}  #{net.RaidId}   {joined} / {seats} WARDENS\n{fill}");
        }

        /// WebGL `?raid=12` pre-fills the join code (the wallet still needs a tap); `?watch=12` starts
        /// spectating straight away (big screen). Android deep links use the same query.
        void ReadLaunchLink(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var link) || link.Query.Length <= 1) return;
            foreach (var part in link.Query[1..].Split('&'))
            {
                var pair = part.Split('=');
                if (pair.Length != 2 || !ulong.TryParse(pair[1], out var id)) continue;
                if (pair[0] == "raid")
                {
                    overlay.SetCode(id.ToString());
                    overlay.SetStatus($"PRIVATE LOBBY #{id}  /  TAP JOIN CODE");
                }
                else if (pair[0] == "watch" && !waiting && !live) JoinRaid(id, true);
            }
        }

        // ------------------------------------------------------------------ spectating

        void StartSpectating() => StartSpectating(false);

        void StartSpectating(bool overviewFirst)
        {
            if (!live) return;
            spectating = true;
            overview = overviewFirst;
            feel.HideResults();
            local.Show(false);
            Cursor.lockState = CursorLockMode.None;
            followIndex = -1;
            // Follow whoever got you, if they're still standing.
            if (!overviewFirst && casterState != null && casterState[Layout.PlayerLastHitBy] != 255)
                followIndex = casterState[Layout.PlayerLastHitBy];
            if (!overview && !AliveIndices().Contains(followIndex)) CycleSpectate(1);
            spectateYaw = yaw;
            var shoulder = rig.GetComponent<CinemachineThirdPersonFollow>();
            shoulder.CameraSide = .5f;
            rig.PreviousStateIsValid = false;
        }

        /// Put the world back the way the shoulder camera expects it.
        void EndSpectatorView()
        {
            spectating = false;
            ShowCanopy(true);
            ShowPlate(null);
            foreach (var actor in remotes.Values) actor.LabelScale(1);
            overlay.SetSpectator(false);
        }

        void LeaveSpectating()
        {
            EndSpectatorView();
            if (watching)
            {
                // A watcher leaves to the menu.
                RaidAgainCleanup();
                overlay.SetStatus("FREE PLAY  /  DEVNET");
                return;
            }
            ShowResults(true);
        }

        void SpectateOverview()
        {
            overview = !overview;
            if (!overview && !AliveIndices().Contains(followIndex)) CycleSpectate(1);
        }

        List<int> AliveIndices() => remoteStates.Values
            .Where(s => s[Layout.PlayerStatus] == 0)
            .Select(s => (int)s[Layout.PlayerIndex])
            .OrderBy(i => i).ToList();

        void CycleSpectate(int direction)
        {
            var alive = AliveIndices();
            if (alive.Count == 0)
            {
                overview = true;
                return;
            }
            overview = false;
            int at = alive.IndexOf(followIndex);
            at = at < 0 ? (direction > 0 ? 0 : alive.Count - 1) : (at + direction + alive.Count) % alive.Count;
            followIndex = alive[at];
        }

        void SpectatorFrame(float dt, double now)
        {
            if (feel.KillcamActive(now)) return;
            if (Keyboard.current is { } keys)
            {
                if (keys.rightArrowKey.wasPressedThisFrame || keys.dKey.wasPressedThisFrame) CycleSpectate(1);
                if (keys.leftArrowKey.wasPressedThisFrame || keys.aKey.wasPressedThisFrame) CycleSpectate(-1);
                if (keys.oKey.wasPressedThisFrame) SpectateOverview();
                if (keys.escapeKey.wasPressedThisFrame) { LeaveSpectating(); return; }
            }

            var alive = AliveIndices();
            if (!overview && !alive.Contains(followIndex)) CycleSpectate(1);
            string seconds = "";
            if (raidState != null)
            {
                int remaining = Math.Max(0, Layout.U16(raidState, Layout.RaidRules + Layout.RuleRaidEndTick) -
                                            (int)Layout.U32(raidState, Layout.RaidTick));
                int s = (int)Math.Ceiling(remaining * tickMs / 1000);
                seconds = $"   ·   {s / 60}:{s % 60:00}";
            }

            Actor target = null;
            byte[] state = null;
            if (!overview && keyOfIndex.TryGetValue(followIndex, out var key))
            {
                remotes.TryGetValue(key, out target);
                remoteStates.TryGetValue(key, out state);
            }
            bool following = target != null && state != null;
            ShowCanopy(following);
            foreach (var actor in remotes.Values) actor.LabelScale(following ? 1 : 6);
            ShowPlate(target != null && state != null ? target : null);
            if (target != null && state != null)
            {
                bool bot = state[Layout.PlayerIsBot] != 0;
                overlay.SetSpectator(true, $"SPECTATING  {(bot ? "BOT  ·  " : "")}WARDEN {followIndex + 1}   ·   {alive.Count} ALIVE{seconds}");
                // Follow the player's own view, slightly higher than the shoulder camera.
                float aimYaw = target.Aim.eulerAngles.y;
                spectateYaw = Mathf.LerpAngle(spectateYaw, aimYaw, 1 - Mathf.Exp(-dt * 5));
                pivot.SetPositionAndRotation(target.Position + Vector3.up * 1.55f, Quaternion.Euler(14, spectateYaw, 0));
                // The heartbeat and Collector cues follow the player being watched.
                position = new Vector2Int(Layout.I32(state, Layout.PlayerX), Layout.I32(state, Layout.PlayerY));
                partial = Vector2.zero;
            }
            else
            {
                overlay.SetSpectator(true, $"OVERVIEW   ·   {alive.Count} ALIVE{seconds}");
                spectateYaw += dt * 4;
                var centre = WarehouseMap.World(new Vector2Int(3200, 3200));
                pivot.SetPositionAndRotation(centre + Vector3.up * 50, Quaternion.Euler(80, spectateYaw, 0));
            }
        }

        /// Back to the menu without joining anything.
        void RaidAgainCleanup()
        {
            net?.Dispose();
            net = null;
            EndSpectatorView();
            foreach (var actor in remotes.Values) actor.Release();
            remotes.Clear();
            remoteStates.Clear();
            keyOfIndex.Clear();
            feel.Reset();
            resultsShown = false;
            watching = false;
            preview = waiting = live = alive = extracted = false;
            casterState = raidState = killLog = null;
            bagState = null;
            pending.Clear();
            sent = acknowledged = 0;
            serverPosition = default;
            partial = Vector2.zero;
            correction = Vector3.zero;
            moveFinger = aimFinger = -1;
            touchMovement = false;
            Stick = Vector2.zero;
            nextCast = nextFocus = 0;
            lastPhase = default;
            visibleLoadout = visibleSpell = -1;
            interactionSlot = doorPending = selectedItem = -1;
            interactionResult = null;
            interactionResultUntil = bagActionDeadline = doorDeadline = 0;
            Array.Clear(lootableBodies, 0, lootableBodies.Length);
            ClearRaidItems();
            hazardEffects.Hide();
            for (int slot = 0; slot < Layout.BagSlots; slot++) overlay.SetBagItem(slot, "—");
            overlay.SetBagActions(-1, false, false);
            overlay.SetRaidReadout(false);
            overlay.SetPlaying(false);
            overlay.SetBusy(false);
            overlay.SetLobbyInfo("");
            local.Show(true);
            position = map.PreviewSpawn;
            PlaceLocal(position, true);
        }

        /// The big-screen summary for someone who watched without playing.
        void ShowWatcherResults(bool final)
        {
            if (resultsShown && !final) return;
            resultsShown = true;
            var lines = remoteStates.Values.OrderBy(s => s[Layout.PlayerIndex]).Select(s =>
            {
                string who = (s[Layout.PlayerIsBot] != 0 ? "BOT · " : "") + $"WARDEN {s[Layout.PlayerIndex] + 1}";
                string fate = s[Layout.PlayerStatus] switch { 2 => "EXTRACTED", 1 => "DOWN", _ => "STILL INSIDE" };
                return $"{who}   {fate}   {s[Layout.PlayerKills]} ELIM   {s[Layout.PlayerCratesOpened]} RELICS";
            });
            int out_ = remoteStates.Values.Count(s => s[Layout.PlayerStatus] == 2);
            feel.ShowResults(new RaidFeel.Results
            {
                Outcome = "RAID OVER",
                Detail = $"Raid #{net?.RaidId}: {out_} of {remoteStates.Count} Wardens extracted.",
                Body = string.Join("\n", lines),
                RecordUrl = net != null ? $"https://explorer.solana.com/address/{net.RaidAddress}?cluster=devnet" : null,
            });
        }
    }
}
