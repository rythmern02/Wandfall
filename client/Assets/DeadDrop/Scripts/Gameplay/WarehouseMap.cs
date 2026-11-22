using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadDrop.Gameplay
{
    public sealed class WarehouseMap : MonoBehaviour
    {
        [SerializeField] TextAsset source;
        [SerializeField] Material surface;
        [SerializeField] Material signal;
        [SerializeField] Texture2D floorTexture, wallTexture;

        [Serializable]
        sealed class FloorPlan
        {
            public int width, height, tileCm;
            public string[] rows;
            public Door[] doors;
            public int[][] crateSpawns, exits, hotspots;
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
        readonly List<Material> materials = new();
        Material walls, caps, charcoal, amber, ice, kit, visor;
        public Vector2Int PreviewSpawn => TileCm(plan.hotspots[0]) + new Vector2Int(-600, 200);

        public void Configure(TextAsset data, Material lit, Material emissive, Texture2D concreteFloor, Texture2D concreteWall)
        {
            source = data;
            surface = lit;
            signal = emissive;
            floorTexture = concreteFloor;
            wallTexture = concreteWall;
        }

        void Awake()
        {
            plan = JsonConvert.DeserializeObject<FloorPlan>(source.text);
            if (plan.tileCm != 100 || plan.rows.Length != plan.height ||
                Array.Exists(plan.rows, row => row.Length != plan.width))
                throw new InvalidOperationException("Warehouse dimensions disagree with the raid grid.");

            walls = Tint(surface, 0x45565a, .18f);
            caps = Tint(surface, 0x879797, .34f);
            charcoal = Tint(surface, 0x222e32, .24f);
            amber = Tint(signal, 0xf6ab41, .3f, .36f);
            ice = Tint(signal, 0x61e7d5, .35f, .65f);
            kit = Tint(surface, 0x52646a, .18f);
            visor = Tint(signal, 0xb8eddd, .5f, .3f);
            var floor = Tint(surface, 0xb2bab6, .25f);
            floor.mainTexture = floorTexture;
            floor.mainTextureScale = new Vector2(plan.width / 5f, plan.height / 5f);
            var seam = Tint(surface, 0x2b393a, .15f);
            var concrete = Tint(surface, 0x394549, .12f);
            var wallMaterials = new Dictionary<(int length, bool warm), Material>();

            Box(transform, "Concrete slab", new Vector3(plan.width / 2f, -.18f, -plan.height / 2f),
                new Vector3(plan.width, .36f, plan.height), floor, true);
            for (int x = 4; x < plan.width; x += 4)
                Box(transform, "Expansion joint", new Vector3(x, .003f, -plan.height / 2f),
                    new Vector3(.025f, .006f, plan.height), seam);
            for (int y = 4; y < plan.height; y += 4)
                Box(transform, "Expansion joint", new Vector3(plan.width / 2f, .004f, -y),
                    new Vector3(plan.width, .006f, .025f), seam);

            foreach (var hotspot in plan.hotspots)
            {
                var centre = World(TileCm(hotspot));
                var dock = Group(transform, "Cargo staging lane", centre);
                Box(dock, "Loading zone", Vector3.up * .009f, new Vector3(5.4f, .011f, 5.8f), seam);
                foreach (float side in new[] { -1f, 1f })
                {
                    for (int stripe = -2; stripe <= 2; stripe++)
                        Box(dock, "Lane marker", new Vector3(side * 2.64f, .017f, stripe),
                            new Vector3(.072f, .014f, .62f), amber);
                }
            }

            var consumed = new bool[plan.width, plan.height];
            for (int y = 0; y < plan.height; y++)
            for (int x = 0; x < plan.width; x++)
            {
                if (!UnusedWall(x, y, consumed)) continue;
                int width = 1, height = 1;
                while (UnusedWall(x + width, y, consumed)) width++;
                if (width == 1)
                    while (UnusedWall(x, y + height, consumed)) height++;
                for (int j = y; j < y + height; j++)
                for (int i = x; i < x + width; i++) consumed[i, j] = true;

                Vector3 middle = new(x + width / 2f, 1.5f, -y - height / 2f);
                int length = Mathf.Max(width, height);
                bool warm = (x + y) % 5 == 0;
                if (!wallMaterials.TryGetValue((length, warm), out var cladding))
                {
                    cladding = Tint(surface, warm ? 0xc2a47c : 0x8aacae, .2f);
                    cladding.mainTexture = wallTexture;
                    cladding.mainTextureScale = new Vector2(length / 4f, .75f);
                    wallMaterials.Add((length, warm), cladding);
                }
                var wall = Box(transform, "Wall", middle, new Vector3(width, 3, height), cladding, true);
                wall.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.On;
                Box(transform, "Concrete footing", new Vector3(middle.x, .27f, middle.z),
                    new Vector3(width + .012f, .54f, height + .012f), concrete);
                Box(transform, "Steel cap", new Vector3(middle.x, 2.91f, middle.z),
                    new Vector3(width + .018f, .16f, height + .018f), caps);

                for (int p = 2; p < length; p += 4)
                {
                    Vector3 rib = new(x + (width > 1 ? p : .5f), 1.55f, -y - (width > 1 ? .5f : p));
                    Box(transform, "Structural rib", rib,
                        width > 1 ? new Vector3(.16f, 2.7f, 1.045f) : new Vector3(1.045f, 2.7f, .16f), charcoal);
                }
            }

            AddTrusses();

            doorTiles = new int[plan.width, plan.height];
            doors = new GameObject[plan.doors.Length];
            foreach (var door in plan.doors)
            {
                foreach (var tile in door.tiles) doorTiles[tile[0], tile[1]] = door.index + 1;
                Vector3 middle = (World(TileCm(door.tiles[0])) + World(TileCm(door.tiles[1]))) / 2f;
                var frame = Group(transform, $"Shutter {door.index}", middle);
                if (!door.horizontal) frame.localRotation = Quaternion.Euler(0, 90, 0);
                Box(frame, "Header", new Vector3(0, 2.87f, 0), new Vector3(2, .26f, 1.02f), caps);
                Box(frame, "Status bar", new Vector3(0, 2.78f, 0), new Vector3(1.35f, .055f, 1.04f), amber);
                var panel = Box(frame, "Closed gate", new Vector3(0, 1.39f, 0),
                    new Vector3(2, 2.78f, 1), charcoal, true);
                for (int band = 1; band < 6; band++)
                    Box(panel.transform, "Shutter slat", new Vector3(0, band / 6f - .5f, 0),
                        new Vector3(.97f, .022f, 1.01f), walls);
                doors[door.index] = panel;
            }

            crates = new GameObject[plan.crateSpawns.Length];
            for (int i = 0; i < crates.Length; i++)
            {
                var marker = Group(transform, $"Supply {i}", World(TileCm(plan.crateSpawns[i])));
                Box(marker, "Supply case", new Vector3(0, .29f, 0), new Vector3(.9f, .58f, .64f), charcoal);
                Box(marker, "Case lid", new Vector3(0, .59f, 0), new Vector3(.94f, .1f, .68f), walls);
                Box(marker, "Latch", new Vector3(0, .47f, .326f), new Vector3(.21f, .12f, .02f), amber);
                foreach (float x in new[] { -.33f, .33f })
                    Box(marker, "Case strap", new Vector3(x, .59f, 0), new Vector3(.09f, .12f, .69f), amber);
                crates[i] = marker.gameObject;
            }

            exits = new GameObject[plan.exits.Length];
            for (int i = 0; i < exits.Length; i++)
            {
                var marker = Group(transform, $"Extraction marker {i}", World(TileCm(plan.exits[i])));
                Box(marker, "Pad", new Vector3(0, .018f, 0), new Vector3(2.3f, .035f, 2.3f), charcoal);
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(marker, "Landing stripe", new Vector3(side * 1.12f, .04f, 0),
                        new Vector3(.065f, .02f, 2.22f), ice);
                    Box(marker, "Landing stripe", new Vector3(0, .04f, side * 1.12f),
                        new Vector3(2.22f, .02f, .065f), ice);
                }
                Box(marker, "Beacon", new Vector3(-.91f, .79f, -.86f), new Vector3(.13f, 1.58f, .13f), walls);
                Box(marker, "Beacon light", new Vector3(-.91f, 1.62f, -.86f), new Vector3(.2f, .16f, .2f), ice);
                exits[i] = marker.gameObject;
            }
        }

        void AddTrusses()
        {
            var assembly = Group(transform, "Overhead gantries", Vector3.zero);
            var lamp = Tint(signal, 0xffd396, .3f, 1.25f);
            // The gantries sit above the camera and play area. They have no gameplay colliders.
            foreach (var hotspot in plan.hotspots)
            {
                float x = hotspot[0] + .5f;
                int northRow = hotspot[1] - 10;
                int southRow = hotspot[1] + 11;
                float north = -northRow - .5f;
                float south = -southRow - .5f;
                float span = north - south;
                float centre = (north + south) * .5f;
                Box(assembly, "Truss lower chord", new Vector3(x, 5.05f, centre),
                    new Vector3(.26f, .19f, span + .2f), charcoal);
                Box(assembly, "Truss upper chord", new Vector3(x, 6.25f, centre),
                    new Vector3(.23f, .18f, span + .2f), caps);
                for (int brace = 0; brace < 8; brace++)
                {
                    float section = span / 8;
                    var support = Box(assembly, "Truss diagonal", new Vector3(x, 5.65f, north - (brace + .5f) * section),
                        new Vector3(.15f, .12f, Mathf.Sqrt(section * section + 1.44f)), walls);
                    float angle = Mathf.Atan2(1.2f, section) * Mathf.Rad2Deg;
                    support.transform.localRotation = Quaternion.Euler(brace % 2 == 0 ? angle : -angle, 0, 0);
                }
                foreach (int row in new[] { northRow, southRow })
                {
                    // Mount the gantry on a wall tile so the support stays outside the playable floor.
                    int column = NearestWallColumn(row, hotspot[0]);
                    float post = column + .5f;
                    float z = -row - .5f;
                    Box(assembly, "Gantry post", new Vector3(post, 4.63f, z),
                        new Vector3(.34f, 3.27f, .34f), caps);
                    if (column != hotspot[0])
                        Box(assembly, "Wall bracket", new Vector3((x + post) / 2, 5.05f, z),
                            new Vector3(Mathf.Abs(x - post) + .28f, .22f, .32f), charcoal);
                }
                foreach (float z in new[] { centre - 4f, centre + 4f })
                {
                    Box(assembly, "Strip fixture", new Vector3(x, 4.91f, z), new Vector3(.37f, .12f, 3.3f), charcoal);
                    Box(assembly, "Strip diffuser", new Vector3(x, 4.84f, z), new Vector3(.25f, .04f, 3.14f), lamp);
                }
            }
        }

        int NearestWallColumn(int row, int start)
        {
            for (int distance = 0; distance < plan.width; distance++)
            {
                int left = start - distance;
                int right = start + distance;
                if (left >= 0 && plan.rows[row][left] == '#') return left;
                if (right < plan.width && plan.rows[row][right] == '#') return right;
            }
            throw new InvalidOperationException($"Warehouse gantry needs a wall on row {row}.");
        }

        public static Vector3 World(Vector2Int cm) => new(cm.x * .01f, 0, -cm.y * .01f);

        static Vector2Int TileCm(int[] tile) => new(tile[0] * 100 + 50, tile[1] * 100 + 50);

        bool UnusedWall(int x, int y, bool[,] used) =>
            x < plan.width && y < plan.height && plan.rows[y][x] == '#' && !used[x, y];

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

        public Transform AddOperator(Transform root, bool local, out Transform leftLeg, out Transform rightLeg)
        {
            var figure = Group(root, local ? "Local operator" : "Remote operator", Vector3.zero);
            Box(figure, "Jacket", new Vector3(0, 1.22f, 0), new Vector3(.53f, .63f, .31f), kit);
            Box(figure, "Carrier", new Vector3(0, 1.25f, .078f), new Vector3(.47f, .43f, .3f), charcoal);
            Box(figure, "Utility pack", new Vector3(0, 1.24f, -.19f), new Vector3(.42f, .46f, .19f), charcoal);
            Box(figure, "Pack stripe", new Vector3(0, 1.31f, -.287f), new Vector3(.31f, .06f, .012f), local ? ice : amber);
            Box(figure, "Helmet", new Vector3(0, 1.69f, 0), new Vector3(.33f, .33f, .32f), charcoal);
            Box(figure, "Visor", new Vector3(0, 1.69f, .166f), new Vector3(.25f, .105f, .02f), visor);
            leftLeg = AddLeg(figure, -.15f);
            rightLeg = AddLeg(figure, .15f);
            foreach (float side in new[] { -1f, 1f })
            {
                var arm = Box(figure, "Sleeve", new Vector3(side * .31f, 1.2f, .074f),
                    new Vector3(.166f, .44f, .17f), kit);
                arm.transform.localRotation = Quaternion.Euler(-25, 0, side * 9);
                Box(figure, "Glove", new Vector3(side * .34f, .97f, .158f), new Vector3(.13f, .16f, .13f), charcoal);
            }
            return figure;
        }

        Transform AddLeg(Transform figure, float x)
        {
            var hip = Group(figure, "Hip", new Vector3(x, .9f, 0));
            Box(hip, "Trouser", new Vector3(0, -.37f, 0), new Vector3(.21f, .72f, .23f), kit);
            Box(hip, "Boot", new Vector3(0, -.82f, .045f), new Vector3(.23f, .17f, .31f), charcoal);
            return hip;
        }

        Material Tint(Material sourceMaterial, int rgb, float smoothness, float glow = 0)
        {
            var material = new Material(sourceMaterial);
            var color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            if (glow > 0) material.SetColor("_EmissionColor", (Color)color * glow);
            materials.Add(material);
            return material;
        }

        static Transform Group(Transform parent, string name, Vector3 position)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            return child;
        }

        static GameObject Box(Transform parent, string name, Vector3 position, Vector3 scale, Material material, bool solid = false)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = scale;
            var renderer = box.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var collider = box.GetComponent<Collider>();
            collider.enabled = solid;
            if (!solid) Destroy(collider);
            return box;
        }

        void OnDestroy()
        {
            foreach (var material in materials) Destroy(material);
        }
    }
}
