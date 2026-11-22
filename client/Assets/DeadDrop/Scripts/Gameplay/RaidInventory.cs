using System;
using DeadDrop.Chain;
using Solana.Unity.Wallet;
using UnityEngine;

namespace DeadDrop.Gameplay
{
    public sealed partial class RaidClient
    {
        const int PouchCount = Layout.MaxPlayers * 2;
        readonly Vector2Int[] bodies = new Vector2Int[Layout.MaxPlayers];
        readonly bool[] lootableBodies = new bool[Layout.MaxPlayers];
        byte[] bagState, killLog;
        int selectedItem = -1, doorPending = -1, previousDoorState;
        double bagActionDeadline, doorDeadline;
        bool bagCursor;

        bool CanChangeBag(double now) => live && alive && net.Connected && bagState != null && now >= bagActionDeadline;

        int ItemKind(int slot) => bagState == null || (uint)slot >= Layout.BagSlots ? 0
            : bagState[Layout.BagItems + slot * Layout.ItemSize];

        void SelectItem(int slot) => selectedItem = selectedItem == slot ? -1 : slot;

        void ApplyBagItem(bool drop)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            int kind = ItemKind(selectedItem);
            if (!CanChangeBag(now) || kind == 0) return;
            if (!drop && kind < 2) return;
            int pouch = drop ? DropDestination() : -1;
            bool sent = drop ? pouch >= 0 && net.TryDropItem((byte)selectedItem, (byte)pouch)
                : net.TryUseItem((byte)selectedItem);
            if (sent) bagActionDeadline = now + InteractionAckSeconds;
        }

        Vector2Int PouchPoint(int index) => AccountPoint(raidState, Layout.RaidPouches + index * Layout.PouchPositionSize);

        static Vector2Int AccountPoint(byte[] state, int offset) => new(Layout.I32(state, offset), Layout.I32(state, offset + 4));

        bool PouchPresent(int index) => raidState[Layout.RaidPouches + index * Layout.PouchPositionSize + 8] != 0;

        bool PouchesAvailable => raidState.Length >= Layout.RaidPouches + PouchCount * Layout.PouchPositionSize;

        int DropDestination()
        {
            if (casterState == null || !PouchesAvailable) return -1;
            int first = casterState[Layout.PlayerIndex] * 2;
            if (!PouchPresent(first)) return 0;
            if (!PouchPresent(first + 1)) return 1;
            int radius = InteractionRadius(false);
            if (WarehouseMap.InRange(serverPosition, PouchPoint(first), radius)) return 0;
            return WarehouseMap.InRange(serverPosition, PouchPoint(first + 1), radius) ? 1 : -1;
        }

        void UpdateDroppedPouches()
        {
            if (!PouchesAvailable) return;
            for (int i = 0; i < PouchCount; i++) map.ShowPouch(i, PouchPoint(i), PouchPresent(i));
        }

        void ObserveBody(byte[] state, Vector2Int point)
        {
            if (state.Length <= Layout.PlayerBagNonempty || state[Layout.PlayerIndex] >= bodies.Length) return;
            int index = state[Layout.PlayerIndex];
            bodies[index] = point;
            lootableBodies[index] = state[Layout.PlayerStatus] == 1 && state[Layout.PlayerBagNonempty] != 0;
            map.ShowPouch(PouchCount + index, point, lootableBodies[index]);
        }

        string NearbyUtility(out int index)
        {
            index = -1;
            int radius = InteractionRadius(false);
            if (doorPending >= 0) return "CONFIRMING DOOR…";
            bool room = false;
            for (int i = 0; i < Layout.BagSlots; i++) room |= ItemKind(i) == 0;
            if (room && CanChangeBag(Time.realtimeSinceStartupAsDouble) && PouchesAvailable)
            {
                for (int i = 0; i < PouchCount; i++)
                {
                    if (!PouchPresent(i) || !WarehouseMap.InRange(serverPosition, PouchPoint(i), radius)) continue;
                    index = i;
                    return "PICK UP POUCH";
                }
                for (int i = 0; i < bodies.Length; i++)
                {
                    if (!lootableBodies[i] || !WarehouseMap.InRange(serverPosition, bodies[i], radius)) continue;
                    index = i;
                    return "RECOVER BAG";
                }
            }
            index = map.NearbyDoor(raidState, serverPosition, radius);
            return index < 0 ? null : raidState[Layout.RaidDoors + index] == 0 ? "OPEN DOOR" : "CLOSE DOOR";
        }

        PublicKey RaidOwner(int index) => new(raidState.AsSpan(Layout.RaidPlayers + index * 32, 32).ToArray());

        void InteractWithNearbyUtility()
        {
            string action = NearbyUtility(out int index);
            if (index < 0) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (action == "PICK UP POUCH")
            {
                int owner = index / 2;
                if (net.TryPickupPouch(RaidOwner(owner), (byte)owner, (byte)(index % 2)))
                    bagActionDeadline = now + InteractionAckSeconds;
            }
            else if (action == "RECOVER BAG")
            {
                if (net.TryPickupBody(RaidOwner(index))) bagActionDeadline = now + InteractionAckSeconds;
            }
            else if (net.TryToggleDoor((byte)index))
            {
                doorPending = index;
                previousDoorState = raidState[Layout.RaidDoors + index];
                doorDeadline = now + InteractionAckSeconds;
            }
        }

        void UpdateRaidItems(double now)
        {
            int kind = ItemKind(selectedItem);
            bool ready = CanChangeBag(now);
            overlay.SetBagActions(selectedItem, ready && kind is >= 2 and <= 4,
                ready && kind != 0 && DropDestination() >= 0);
            if (doorPending >= 0 && (now >= doorDeadline || raidState[Layout.RaidDoors + doorPending] != previousDoorState))
                doorPending = -1;
            if (killLog == null) return;
            int count = Math.Min((int)killLog[Layout.LogKillCount], Layout.MaxPlayers);
            string feed = "";
            for (int i = count - 1; i >= Math.Max(0, count - 3); i--)
            {
                int item = Layout.LogKills + i * Layout.KillSize;
                uint tick = Layout.U32(killLog, item);
                if (hazards.Tick > tick && (hazards.Tick - tick) * tickMs > 9000) break;
                int killer = killLog[item + 4], victim = killLog[item + 5], cause = killLog[item + 6], spell = killLog[item + 7];
                string Warden(int index) => casterState != null && index == casterState[Layout.PlayerIndex] ? "You" : $"Warden {index + 1}";
                string line = cause switch
                {
                    1 when spell < SpellCatalog.OffensiveCount => $"{Warden(killer)} · {SpellCatalog.Name((SpellKind)spell)} · {Warden(victim)}",
                    2 => $"Storm caught {Warden(victim)}",
                    3 => $"Collector caught {Warden(victim)}",
                    _ => $"{Warden(victim)} fell",
                };
                if (feed.Length > 0) feed += "\n";
                feed += line;
            }
            overlay.SetKillFeed(feed);
        }

        void ClearRaidItems()
        {
            for (int i = 0; i < PouchCount + Layout.MaxPlayers; i++) map.ShowPouch(i, default, false);
            overlay.SetKillFeed("");
            bagCursor = false;
        }
    }
}
