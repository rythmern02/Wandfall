using System;
using Newtonsoft.Json;
using UnityEngine;

namespace DeadDrop.Gameplay
{
    public sealed class WarehouseMap : MonoBehaviour
    {
        [SerializeField] TextAsset source;
        [SerializeField] Material surface;
        [SerializeField] Material signal, atmosphere;
        [SerializeField] Texture2D forestFloor, oakBark, oakNormal;

        [Serializable]
        sealed class FloorPlan
        {
            public int width, height, tileCm;
            public string[] rows;
            public Door[] doors;
            public int[][] crateSpawns, exits;
        }

        [Serializable]
        sealed class Door
        {
            public int index;
            public int[][] tiles;
            public bool horizontal;
        }

        FloorPlan plan;
        int[,] doorTiles;
        GameObject[] doors, crates, exits;
        readonly GameObject[] dropped = new GameObject[Chain.Layout.MaxPlayers * 3];
        MoonrootForest scenery;
        public Vector2Int PreviewSpawn => new(1810, 3260);
        internal Vector2Int SizeCm => new(plan.width * plan.tileCm, plan.height * plan.tileCm);
        internal Transform CreateCollector() => scenery.Collector(transform);

        internal int NearbyDoor(byte[] state, Vector2Int position, int radius)
        {
            int nearest = -1;
            float best = float.PositiveInfinity;
            foreach (var door in plan.doors)
            {
                int mode = state[Chain.Layout.RaidDoors + door.index];
                if (mode > 1) continue;
                var a = TileCm(door.tiles[0]);
                var b = TileCm(door.tiles[1]);
                var centre = (a + b) / 2;
                if (!InRange(position, centre, radius)) continue;
                bool Occupied(Vector2Int tile) => Mathf.Abs(position.x - tile.x) < 75 && Mathf.Abs(position.y - tile.y) < 75;
                if (mode == 1 && (Occupied(a) || Occupied(b))) continue;
                float distance = (position - centre).sqrMagnitude;
                if (distance >= best) continue;
                nearest = door.index;
                best = distance;
            }
            return nearest;
        }

        internal void ShowPouch(int slot, Vector2Int point, bool visible)
        {
            if (visible)
            {
                if (dropped[slot] == null)
                {
                    dropped[slot] = scenery.Relic(transform, World(point));
                    dropped[slot].name = "Dropped pouch";
                }
                dropped[slot].transform.localPosition = World(point);
            }
            if (dropped[slot] != null && dropped[slot].activeSelf != visible) dropped[slot].SetActive(visible);
        }

        internal Texture2D CreateMinimap()
        {
            var texture = new Texture2D(plan.width, plan.height, TextureFormat.RGBA32, false)
            {
                name = "Moonroot minimap terrain",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[plan.width * plan.height];
            for (int y = 0; y < plan.height; y++)
            for (int x = 0; x < plan.width; x++)
                pixels[(plan.height - 1 - y) * plan.width + x] = plan.rows[y][x] == '#'
                    ? new Color32(62, 91, 94, 255) : new Color32(23, 40, 45, 255);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        public void Configure(TextAsset data, Material lit, Material emissive, Material mist, Texture2D ground, Texture2D bark, Texture2D barkNormal)
        {
            source = data;
            surface = lit;
            signal = emissive;
            atmosphere = mist;
            forestFloor = ground;
            oakBark = bark;
            oakNormal = barkNormal;
        }

        void Awake()
        {
            plan = JsonConvert.DeserializeObject<FloorPlan>(source.text);
            if (plan.tileCm != 100 || plan.rows.Length != plan.height ||
                Array.Exists(plan.rows, row => row.Length != plan.width))
                throw new InvalidOperationException("Warehouse dimensions disagree with the raid grid.");

            scenery = new MoonrootForest(transform, surface, signal, atmosphere, forestFloor, oakBark, oakNormal);
            scenery.Build(plan.rows, plan.width, plan.height);

            doorTiles = new int[plan.width, plan.height];
            doors = new GameObject[plan.doors.Length];
            foreach (var door in plan.doors)
            {
                foreach (var tile in door.tiles) doorTiles[tile[0], tile[1]] = door.index + 1;
                var centre = (World(TileCm(door.tiles[0])) + World(TileCm(door.tiles[1]))) / 2f;
                doors[door.index] = scenery.Gate(transform, centre, !door.horizontal);
            }

            crates = Array.ConvertAll(plan.crateSpawns, point => scenery.Relic(transform, World(TileCm(point))));
            exits = Array.ConvertAll(plan.exits, point => scenery.Exit(transform, World(TileCm(point))));
        }

        public static Vector3 World(Vector2Int cm) => new(cm.x * .01f, 0, -cm.y * .01f);

        static Vector2Int TileCm(int[] tile) => new(tile[0] * 100 + 50, tile[1] * 100 + 50);

        internal static bool InRange(Vector2Int position, Vector2Int target, int radius)
        {
            var delta = position - target;
            // Rust floors the integer square root before comparing to the radius.
            return delta.sqrMagnitude < (long)(radius + 1) * (radius + 1);
        }

        internal bool TryInteractionPoint(byte[] state, bool extract, int slot, out Vector2Int point)
        {
            point = default;
            int spawn;
            int[][] points;
            if (extract)
            {
                if ((uint)slot >= 3 || Chain.Layout.U32(state, Chain.Layout.RaidTick) <
                    Chain.Layout.U16(state, Chain.Layout.RaidRules + Chain.Layout.RuleExitsOpenTick)) return false;
                spawn = state[Chain.Layout.RaidExits + slot];
                points = plan.exits;
            }
            else
            {
                if ((uint)slot >= Mathf.Min(state[Chain.Layout.RaidCrateCount], Chain.Layout.MaxCrates)) return false;
                int offset = Chain.Layout.RaidCrates + slot * 3;
                if (state[offset + 1] != 0) return false;
                spawn = state[offset];
                points = plan.crateSpawns;
            }
            if (spawn >= points.Length) return false;
            point = TileCm(points[spawn]);
            return true;
        }

        internal int FindInteraction(byte[] state, Vector2Int position, bool extract, int radius)
        {
            int count = extract ? 3 : Mathf.Min(state[Chain.Layout.RaidCrateCount], Chain.Layout.MaxCrates);
            int nearest = -1;
            float bestDistance = float.PositiveInfinity;
            for (int slot = 0; slot < count; slot++)
            {
                if (!TryInteractionPoint(state, extract, slot, out var point) || !InRange(position, point, radius)) continue;
                float distance = (position - point).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                nearest = slot;
            }
            return nearest;
        }

        bool Blocked(int x, int y)
        {
            int tx = Mathf.FloorToInt(x * .01f), ty = Mathf.FloorToInt(y * .01f);
            if (tx < 0 || ty < 0 || tx >= plan.width || ty >= plan.height || plan.rows[ty][tx] == '#')
                return true;
            int door = doorTiles[tx, ty];
            return door > 0 && doors[door - 1].activeSelf;
        }

        bool Fits(int x, int y) =>
            !Blocked(x - 25, y - 25) && !Blocked(x + 25, y - 25) &&
            !Blocked(x - 25, y + 25) && !Blocked(x + 25, y + 25);

        // The same integer ground-plane box and axis order as geom.rs.
        public Vector2Int Slide(Vector2Int position, Vector2Int delta)
        {
            int steps = Mathf.Max(1, Mathf.FloorToInt(delta.magnitude) / 20);
            var result = position;
            for (int step = 1; step <= steps; step++)
            {
                int x = position.x + delta.x * step / steps;
                int y = position.y + delta.y * step / steps;
                if (Fits(x, result.y)) result.x = x;
                if (Fits(result.x, y)) result.y = y;
            }
            return result;
        }

        public bool ClearLine(Vector2Int from, Vector2Int to)
        {
            Vector2Int delta = to - from;
            int steps = Mathf.Max(1, Mathf.FloorToInt(delta.magnitude) / 25);
            for (int i = 0; i <= steps; i++)
                if (Blocked(from.x + delta.x * i / steps, from.y + delta.y * i / steps)) return false;
            return true;
        }

        public void SetRaidObjects(byte[] state)
        {
            for (int i = 0; i < doors.Length; i++)
                doors[i].SetActive(state[Chain.Layout.RaidDoors + i] == 0);
            int crateCount = Mathf.Min(state[Chain.Layout.RaidCrateCount], Chain.Layout.MaxCrates);
            uint tick = Chain.Layout.U32(state, Chain.Layout.RaidTick);
            bool exitsOpen = tick >= Chain.Layout.U16(state, Chain.Layout.RaidRules + Chain.Layout.RuleExitsOpenTick);
            for (int i = 0; i < crates.Length; i++)
            {
                bool present = false;
                for (int slot = 0; slot < crateCount; slot++)
                {
                    int offset = Chain.Layout.RaidCrates + slot * 3;
                    present |= state[offset] == i && state[offset + 1] == 0;
                }
                crates[i].SetActive(present);
            }
            for (int i = 0; i < exits.Length; i++)
                exits[i].SetActive(exitsOpen && (state[Chain.Layout.RaidExits] == i ||
                    state[Chain.Layout.RaidExits + 1] == i || state[Chain.Layout.RaidExits + 2] == i));
        }

        void OnDestroy() => scenery?.Dispose();
    }
}
