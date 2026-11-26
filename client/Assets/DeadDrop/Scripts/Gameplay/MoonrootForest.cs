using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DeadDrop.Gameplay
{
    sealed class MoonrootForest : IDisposable
    {
        public const int HollowX = 24;
        public const int HollowNorth = 29;
        public const int HollowSouth = 34;
        public static readonly Vector3 HollowCentre = new(25, 0, -32.5f);
        const int SectorSize = 16;

        readonly Transform root;
        readonly System.Random rng = new(532107);
        readonly List<Object> generated = new();
        readonly Dictionary<(int x, int z, Material material), Surface> batches = new();
        readonly Material loam, bark, heartwood, moss, fern, tips, canopy, canopyLight, distant,
            stone, bronze, amber, spirit, vine, haze, firefly;
        readonly Material collectorCloth, collectorBone, bannerCloth, amethyst, wetSlate, violetLeaves;

        sealed class Surface
        {
            public readonly List<Vector3> Points = new();
            public readonly List<Vector2> UV = new();
            public readonly List<int> Faces = new();

            public void Vertex(Vector3 p, Vector2 uv)
            {
                Points.Add(p);
                UV.Add(uv);
            }

            public void Face(int a, int b, int c)
            {
                Faces.Add(a);
                Faces.Add(b);
                Faces.Add(c);
            }

            public void Quad(int a, int b, int c, int d)
            {
                Face(a, b, c);
                Face(a, c, d);
            }
        }

        public MoonrootForest(Transform parent, Material lit, Material glow, Material atmosphere, Texture2D ground, Texture2D oak, Texture2D oakNormal)
        {
            root = Group(parent, "Moonroot Grove", Vector3.zero);
            loam = Tint(lit, "Moss and leaf litter", 0xa9b49a, .27f, ground);
            bark = Tint(lit, "Wet oak bark", 0xb0a295, .35f, oak);
            heartwood = Tint(lit, "Exposed heartwood", 0xc49665, .32f, oak);
            if (oakNormal != null)
            {
                foreach (var wood in new[] { bark, heartwood })
                {
                    wood.SetTexture("_BumpMap", oakNormal);
                    wood.SetFloat("_BumpScale", .67f);
                    wood.EnableKeyword("_NORMALMAP");
                }
            }
            moss = Tint(lit, "Moss", 0x4b674e, .12f, ground);
            stone = Tint(lit, "Slate", 0x4d6466, .33f);
            fern = Tint(lit, "Fern", 0x4d825d, .28f, twoSided: true);
            tips = Tint(lit, "Young fronds", 0x77a768, .28f, twoSided: true);
#if UNITY_ANDROID && !UNITY_EDITOR
            var foliageShader = Resources.Load<Shader>("MoonrootFerns");
            if (foliageShader != null)
            {
                fern.shader = foliageShader;
                tips.shader = foliageShader;
            }
#endif
            canopy = Tint(lit, "Deep canopy", 0x294e49, .22f, ground);
            canopyLight = Tint(lit, "Broadleaf canopy", 0x426b57, .24f, ground);
            distant = Tint(lit, "Distant canopy", 0x30504e, .16f);
            vine = Tint(lit, "Lianas", 0x474c30, .23f);
            bronze = Tint(lit, "Ritual bronze", 0xae7e52, .59f);
            bronze.SetFloat("_Metallic", .46f);
            bannerCloth = Tint(lit, "Veil Academy velvet", 0x282047, .18f, twoSided: true);
            amethyst = Tint(glow, "Amethyst facets", 0x9856f2, .74f, emission: .65f);
            wetSlate = Tint(lit, "Rain-dark slate", 0x4c566a, .78f);
            violetLeaves = Tint(lit, "Moonviolet petals", 0x534183, .2f, twoSided: true);
            amber = Tint(glow, "Lantern flame", 0xffae59, .34f, twoSided: true, emission: 3.0f);
            spirit = Tint(glow, "Moonroot light", 0x6cfff0, .48f, twoSided: true, emission: 2.3f);
            collectorCloth = Tint(lit, "Collector veil", 0x38404a, .19f, twoSided: true);
            collectorBone = Tint(lit, "Weathered Collector mask", 0xa8b5aa, .36f);
            haze = new Material(atmosphere) { name = "Cold ground haze" };
            haze.SetColor("_BaseColor", new Color32(103, 147, 153, 255));
            haze.SetFloat("_Density", .32f);
            firefly = new Material(atmosphere) { name = "Firefly glimmer" };
            firefly.SetColor("_BaseColor", new Color(1.24f, 2.8f, 1.93f));
            firefly.SetFloat("_Density", .97f);
            firefly.SetFloat("_Drift", 0);
            generated.Add(haze);
            generated.Add(firefly);
        }

        public void Build(string[] rows, int width, int height)
        {
            var earth = new Surface();
            const int step = 2;
            int columns = (width + 16) / step + 1;
            int lines = (height + 16) / step + 1;
            for (int z = 0; z < lines; z++)
            for (int x = 0; x < columns; x++)
            {
                float wx = x * step - 8, wz = 8 - z * step;
                // Relief only goes below the authoritative floor.
                float level = -.065f * Mathf.PerlinNoise(wx * .21f + 100, wz * .21f + 100);
                earth.Vertex(new Vector3(wx, level, wz), new Vector2(wx, -wz) / 2f);
                if (x == 0 || z == 0) continue;
                int corner = z * columns + x;
                earth.Quad(corner - columns - 1, corner - columns, corner, corner - 1);
            }
            Render(earth, loam, "Leaf-litter floor");

            var blocked = Group(root, "Raid grid colliders", Vector3.zero);
            ColliderBox(blocked, "Ground collision", new Vector3(width / 2f, -.18f, -height / 2f),
                new Vector3(width, .36f, height));
            var merged = new bool[width, height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!Unmerged(x, y)) continue;
                int length = 1, depth = 1;
                while (Unmerged(x + length, y)) length++;
                if (length == 1)
                    while (Unmerged(x, y + depth)) depth++;
                for (int j = y; j < y + depth; j++)
                for (int i = x; i < x + length; i++) merged[i, j] = true;

                ColliderBox(blocked, "Forest barrier", new Vector3(x + length / 2f, 1.5f, -y - depth / 2f),
                    new Vector3(length, 3, depth));
            }

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (rows[y][x] != '#' || IsHollowRoot(x, y)) continue;
                var point = new Vector3(x + .5f, 0, -y - .5f);
                bool boundary = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                if (!boundary && (x * 5 + y * 7) % 4 != 0)
                {
                    Boulder(point, new Vector3(.51f, Range(1.05f, 1.53f), .53f));
                    continue;
                }
                if (!boundary || (x + y) % 3 == 0)
                    Tree(point, Range(7f, 13.2f), Range(.37f, .52f), false);
            }

            // Exterior tree layers are beyond the playable collision grid.
            for (int i = 0; i < 112; i++)
            {
                int side = i % 4;
                float along = Range(-12, width + 12), away = Range(2.6f, 17.5f);
                var point = side switch
                {
                    0 => new Vector3(along, 0, away),
                    1 => new Vector3(along, 0, -height - away),
                    2 => new Vector3(-away, 0, -along),
                    _ => new Vector3(width + away, 0, -along)
                };
                Tree(point, Range(9.5f, 16.5f), Range(.28f, .65f), true);
            }
            Hollow();
            Undergrowth(rows, width, height);
            MarkHollowApproach();
            foreach (var entry in batches)
                Render(entry.Value, entry.Key.material, entry.Key.material.name);
            batches.Clear();
            AddMist();
            AddFireflies();

            bool Unmerged(int x, int y) => x < width && y < height && rows[y][x] == '#' && !merged[x, y];
        }

        void MarkHollowApproach()
        {
            Vector3 centre = HollowCentre;
            Vector3 crest = centre + new Vector3(-1.99f, 3.78f, 0);
            var frame = Batch(crest, bronze);
            var enamel = Batch(crest, spirit);
            Vector3 horizontal = Vector3.forward;
            Vector3 vertical = Vector3.up;

            // A bronze moon dial above the western aperture keeps the grove's landmark legible.
            RingBand(frame, crest, horizontal, vertical, .71f, .78f, 0, Mathf.PI * 2, 28);
            RingBand(frame, crest, horizontal, vertical, .58f, .61f, 0, Mathf.PI * 2, 28);
            RingBand(frame, crest, horizontal, vertical, .83f, .85f, 0, Mathf.PI * 2, 36);
            RingBand(enamel, crest - Vector3.right * .012f, horizontal, vertical,
                .66f, .68f, .22f, 2.92f, 15);
            RingBand(enamel, crest - Vector3.right * .012f, horizontal, vertical,
                .66f, .68f, 3.36f, 6.04f, 15);
            for (int side = -1; side <= 1; side += 2)
                Tube(frame, new[] { crest + new Vector3(0, .61f, side * .44f), crest + new Vector3(.24f, 1.09f, side * .58f) },
                    new[] { .027f, .033f }, 6, 0);
            for (int i = 0; i < 12; i++)
            {
                float angle = i * Mathf.PI / 6;
                var radial = horizontal * Mathf.Cos(angle) + vertical * Mathf.Sin(angle);
                var tangent = horizontal * -Mathf.Sin(angle) + vertical * Mathf.Cos(angle);
                Leaf(i % 3 == 0 ? enamel : frame, crest + radial * .51f,
                    crest + radial * (i % 3 == 0 ? .99f : .65f), tangent * .028f);
            }

            const int crescentSegments = 18;
            for (int i = 0; i < crescentSegments; i++)
            {
                Vector3 At(int segment, bool inner)
                {
                    float t = segment / (float)crescentSegments;
                    float angle = Mathf.Lerp(1.17f, 5.113185f, t);
                    float edge = .39f * Mathf.Cos(angle) + (inner ? .25f * Mathf.Sin(Mathf.PI * t) : 0);
                    return crest - Vector3.right * .02f + horizontal * edge + vertical * (.39f * Mathf.Sin(angle));
                }
                OrnamentQuad(enamel, At(i, false), At(i + 1, false), At(i + 1, true), At(i, true));
            }

            for (int side = -1; side <= 1; side += 2)
            {
                Banner(centre + new Vector3(-2.07f, 3.03f, side * 1.55f));
                CrystalBed(centre + new Vector3(-3.47f, -.02f, side * 1.74f), 1);
                CrystalBed(centre + new Vector3(-6.76f, -.02f, side * 1.27f), .75f);
            }

            for (int step = 0; step < 9; step++)
            {
                var at = centre + new Vector3(-6.15f + step * .64f, .022f, Mathf.Sin(step * 1.1f) * .18f);
                var stones = Batch(at, wetSlate);
                Organic(stones, at, new Vector3(.36f, .048f, .61f + .12f * Mathf.Cos(step)), 8, 3);
                if (step % 2 == 1)
                {
                    var ink = Batch(at, bronze);
                    Vector3 inset = at + Vector3.up * .043f;
                    Leaf(ink, inset - Vector3.forward * .25f, inset + Vector3.forward * .25f, Vector3.right * .027f);
                }
            }
        }

        void Banner(Vector3 at)
        {
            var cloth = Batch(at, bannerCloth);
            var gold = Batch(at, bronze);
            Vector3 Corner(float y, float z) => at + new Vector3(.024f * Mathf.Cos(z * 13), y, z);
            const float width = .285f;
            for (int col = 0; col < 8; col++)
            {
                float a = Mathf.Lerp(-width, width, col / 8f);
                float b = Mathf.Lerp(-width, width, (col + 1) / 8f);
                float hemA = -1.19f + Mathf.Abs(a) * .72f;
                float hemB = -1.19f + Mathf.Abs(b) * .72f;
                OrnamentQuad(cloth, Corner(0, a), Corner(0, b), Corner(hemB, b), Corner(hemA, a));
                OrnamentQuad(gold, Corner(hemA + .027f, a) - Vector3.right * .003f,
                    Corner(hemB + .027f, b) - Vector3.right * .003f,
                    Corner(hemB, b) - Vector3.right * .003f, Corner(hemA, a) - Vector3.right * .003f);
            }
            Tube(gold, new[] { at - Vector3.forward * .36f, at + Vector3.forward * .36f },
                new[] { .026f, .026f }, 8, 0);
            RingBand(gold, at + new Vector3(-.035f, -.40f, 0), Vector3.forward, Vector3.up,
                .095f, .125f, .68f, 5.60f, 20);
        }

        void CrystalBed(Vector3 at, float scale)
        {
            var gems = Batch(at, amethyst);
            for (int i = 0; i < 5; i++)
            {
                float angle = i * 2.39996f;
                var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                float height = scale * (.53f - i * .073f);
                var start = at + radial * (.07f * i * scale);
                var end = start + Vector3.up * height + radial * (height * .42f);
                Tube(gems, new[] { start, Vector3.Lerp(start, end, .72f), end },
                    new[] { height * .19f, height * .17f, .008f }, 6, 0);
            }
        }

        static void RingBand(Surface surface, Vector3 centre, Vector3 horizontal, Vector3 vertical,
            float inner, float outer, float from, float to, int segments)
        {
            for (int i = 0; i < segments; i++)
            {
                float a = Mathf.Lerp(from, to, i / (float)segments);
                float b = Mathf.Lerp(from, to, (i + 1) / (float)segments);
                var start = horizontal * Mathf.Cos(a) + vertical * Mathf.Sin(a);
                var end = horizontal * Mathf.Cos(b) + vertical * Mathf.Sin(b);
                OrnamentQuad(surface, centre + start * outer, centre + end * outer,
                    centre + end * inner, centre + start * inner);
            }
        }

        static void OrnamentQuad(Surface surface, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int first = surface.Points.Count;
            surface.Vertex(a, Vector2.zero);
            surface.Vertex(b, Vector2.right);
            surface.Vertex(c, Vector2.one);
            surface.Vertex(d, Vector2.up);
            surface.Quad(first, first + 1, first + 2, first + 3);
        }

        static bool IsHollowRoot(int x, int y) =>
            x >= HollowX && x < HollowX + 2 &&
            (y >= HollowNorth && y < HollowNorth + 2 || y >= HollowSouth && y < HollowSouth + 2);

        void Tree(Vector3 p, float height, float radius, bool far)
        {
            var tilt = new Vector3(Range(-1.1f, 1.1f), 0, Range(-1.1f, 1.1f));
            var baseWood = Batch(p, bark);
            Tube(baseWood, new[] { p - Vector3.up * .08f, p + Vector3.up * (height * .24f),
                    p + Vector3.up * (height * .62f) + tilt * .38f, p + Vector3.up * height + tilt },
                new[] { radius * 1.18f, radius * .82f, radius * .54f, radius * .08f }, far ? 7 : 10, .19f);
            Vector3 crown = p + Vector3.up * (height * .89f) + tilt;
            int boughs = far ? 3 : 5;
            for (int i = 0; i < boughs; i++)
            {
                float angle = i * Mathf.PI * 2 / boughs + Range(-.46f, .46f);
                var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Vector3 start = p + Vector3.up * (height * Range(.47f, .7f)) + tilt * .4f;
                Vector3 end = crown + radial * Range(1.7f, 3.35f) - Vector3.up * Range(0, height * .17f);
                if (!far || i == 0)
                    Tube(baseWood, new[] { start, Vector3.Lerp(start, end, .52f) - Vector3.up * .33f, end },
                        new[] { radius * .57f, radius * .29f, .023f }, 6, .16f);
                var leaves = far ? distant : i % 3 == 0 ? canopyLight : canopy;
                Organic(Batch(p, leaves), end, new Vector3(Range(1.22f, 2.05f), Range(.65f, 1.24f), Range(1.28f, 2.25f)),
                    far ? 7 : 10, 4);
                if (!far)
                    Organic(Batch(p, canopy), end - radial * .63f + Vector3.up * .53f,
                        new Vector3(1.31f, .95f, 1.49f), 9, 4);
            }
            Organic(Batch(p, far ? distant : canopyLight), crown + Vector3.up * .7f,
                new Vector3(1.94f, 1.03f, 2.07f), 10, 4);
        }

        void Hollow()
        {
            Vector3 c = HollowCentre;
            var trunk = Batch(c, bark);
            var inside = Batch(c, heartwood);
            float north = -HollowNorth - 1f, south = -HollowSouth - 1f;
            // Two grounded buttresses are inside existing blocked tiles. The upper trunk bridges them at canopy height.
            for (int i = 0; i < 2; i++)
            {
                float z = i == 0 ? north : south;
                float sign = i == 0 ? 1 : -1;
                var basePoint = new Vector3(c.x, -.1f, z);
                var mid = new Vector3(c.x, 2.32f, z);
                var rise = new Vector3(c.x + .09f, 4.14f, c.z + sign * 1.08f);
                Tube(trunk, new[] { basePoint, basePoint + Vector3.up * .65f, mid, rise,
                        c + Vector3.up * 6.14f + Vector3.forward * sign * .61f },
                    new[] { 1.04f, .93f, .91f, 1.24f, .98f }, 16, .13f);
                var inner = new Vector3(c.x, 1.04f, z - sign * .81f);
                Tube(inside, new[] { inner - Vector3.up * .93f + Vector3.forward * sign * .07f, inner,
                        mid - Vector3.forward * sign * .83f, rise - Vector3.forward * sign * .47f },
                    new[] { .15f, .13f, .13f, .21f }, 8, .15f);
                for (int j = 0; j < 4; j++)
                {
                    float angle = Range(-1.42f, 1.42f);
                    Vector3 radial = new(Mathf.Sin(angle), 0, sign * Mathf.Cos(angle));
                    var heel = basePoint + radial * .45f + Vector3.up * Range(.64f, 1.47f);
                    var tail = basePoint + radial * Range(1.45f, 3.15f) - Vector3.up * .04f;
                    Tube(trunk, new[] { heel, Vector3.Lerp(heel, tail, .53f) + Vector3.up * .14f, tail },
                        new[] { .36f, .16f, .024f }, 9, .18f);
                }
            }

            Tube(trunk, new[] { c + new Vector3(0, 4.26f, 0), c + new Vector3(.06f, 6.3f, .08f),
                    c + new Vector3(.69f, 9.1f, -.21f), c + new Vector3(1.52f, 12.94f, -.67f),
                    c + new Vector3(1.97f, 16.2f, -.22f) },
                new[] { 1.87f, 2.0f, 1.54f, .91f, .25f }, 20, .16f);
            // Bark ceiling is only a camera obstacle. The whole aperture below it is walkable.
            ColliderBox(root, "Hollow canopy camera collision", c + Vector3.up * 4.48f, new Vector3(2.9f, .35f, 2.85f));

            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * .25f + Range(-.21f, .21f);
                var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                float height = Range(7.7f, 12.6f);
                var fork = c + Vector3.up * height + radial * Range(3.9f, 5.7f);
                var end = fork + radial * Range(1.55f, 2.8f) + Vector3.up * Range(1.4f, 3.4f);
                var entry = c + new Vector3(.64f, height - 2.9f, 0);
                Tube(trunk, new[] { entry, c + radial * 2.5f + Vector3.up * (height - .75f), fork, end },
                    new[] { .76f, .45f, .29f, .035f }, 11, .16f);
                for (int j = 0; j < 3; j++)
                {
                    var foliage = Vector3.Lerp(fork, end, j * .42f) + Vector3.up * .9f +
                        new Vector3(Range(-.78f, .78f), Range(-.3f, .4f), Range(-1.1f, 1.1f));
                    Organic(Batch(c, j % 2 == 0 ? canopy : canopyLight), foliage,
                        new Vector3(Range(1.7f, 2.68f), Range(.8f, 1.8f), Range(1.65f, 2.72f)), 13, 5);
                }
                if (i % 2 == 0)
                {
                    var drift = new Vector3(Range(-.37f, .37f), -Range(1.2f, 2.15f), Range(-.35f, .35f));
                    Tube(Batch(c, vine), new[] { fork, fork + drift * .45f + Vector3.forward * .19f, fork + drift },
                        new[] { .07f, .04f, .011f }, 6, .15f);
                }
            }

            // Curved inner ribs make the two openings read as one hollow under the trunk.
            for (int rib = -1; rib <= 1; rib++)
            {
                float x = rib * .62f;
                Tube(inside, new[] { c + new Vector3(x, .12f, 1.70f), c + new Vector3(x - .14f, 1.81f, 1.58f),
                        c + new Vector3(x + .12f, 3.24f, 1.02f), c + new Vector3(x + .23f, 3.94f, .09f),
                        c + new Vector3(x - .12f, 3.28f, -.98f), c + new Vector3(x, 1.70f, -1.62f),
                        c + new Vector3(x + .16f, .13f, -1.74f) },
                    new[] { .12f, .14f, .12f, .14f, .16f, .13f, .10f }, 9, .18f);
            }

            // The lower chamber has a recognizable path, lantern pairs and a small moon seal.
            for (int side = -1; side <= 1; side += 2)
            {
                Lantern(c + new Vector3(-2.12f, 0, side * 1.61f), 1.14f, true);
                Lantern(c + new Vector3(2.12f, 0, side * 1.58f), .92f, false);
            }
            Seal(c + Vector3.up * .017f, .91f, spirit, 12);
            LightAt(c + new Vector3(-.16f, 2.82f, 0), new Color32(255, 166, 92, 255), 6.2f, 3.35f);
            LightAt(c + new Vector3(-2.2f, 1.84f, 0), new Color32(255, 153, 82, 255), 5.6f, 2.15f);
            LightAt(c + new Vector3(.12f, .59f, .55f), new Color32(102, 244, 232, 255), 3.15f, .68f);
        }

        void Undergrowth(string[] rows, int width, int height)
        {
            for (int y = 1; y < height - 1; y++)
            for (int x = 1; x < width - 1; x++)
            {
                if (rows[y][x] != '.') continue;
                var p = new Vector3(x + Range(.24f, .77f), .01f, -y - Range(.22f, .77f));
                float chance = Mathf.PerlinNoise(x * .15f + 6, y * .16f + 25);
                bool nearPath = Mathf.Abs(p.z + 32.5f + Mathf.Sin(x * .19f) * .55f) < 1.32f;
                if (nearPath && x > 12 && x < 40)
                {
                    if (rng.NextDouble() < .25)
                        Organic(Batch(p, stone), p, new Vector3(Range(.06f, .18f), .05f, Range(.09f, .19f)), 6, 3);
                    continue;
                }
                if (rng.NextDouble() < chance * .44f) Fern(p, Range(.36f, .98f));
                if (rng.NextDouble() < chance * .095f)
                    Organic(Batch(p, moss), p, new Vector3(Range(.16f, .44f), Range(.04f, .16f), Range(.14f, .44f)), 7, 3);
                if (chance > .62f && (x * 37 + y * 19) % 13 == 0)
                    Moonviolets(p);
            }

            var landmarks = new[] { new Vector3(17.3f, 0, -30.45f), new Vector3(19f, 0, -34.7f),
                new Vector3(22.03f, 0, -31.31f), new Vector3(27.93f, 0, -31.46f),
                new Vector3(16f, 0, -34.95f), new Vector3(22.78f, 0, -34.32f) };
            foreach (var point in landmarks)
            {
                for (int i = 0; i < 5; i++)
                {
                    var p = point + new Vector3(Range(-.40f, .38f), .015f, Range(-.32f, .35f));
                    float heightM = Range(.09f, .33f);
                    Tube(Batch(p, moss), new[] { p, p + Vector3.up * heightM }, new[] { .023f, .012f }, 5, .1f);
                    Organic(Batch(p, spirit), p + Vector3.up * heightM,
                        new Vector3(heightM * .3f, heightM * .18f, heightM * .3f), 7, 3);
                }
            }
            Lantern(new Vector3(15.75f, 0, -30.45f), .84f, false);
            Fern(new Vector3(16.82f, 0, -34.12f), 1.12f);
            Fern(new Vector3(18.73f, 0, -30.79f), 1.23f);
            Fern(new Vector3(21.21f, 0, -34.24f), 1.18f);
            Fern(new Vector3(22.22f, 0, -30.27f), 1.07f);
        }

        void Moonviolets(Vector3 point)
        {
            var petals = Batch(point, violetLeaves);
            for (int i = 0; i < 7; i++)
            {
                float angle = 2.39996f * i + point.x;
                var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Vector3 bud = point + radial * (.07f + .022f * i) + Vector3.up * (.18f + .016f * i);
                Leaf(petals, point + radial * .04f, bud, Vector3.Cross(radial, Vector3.up) * .027f);
            }
        }

        void Fern(Vector3 p, float height)
        {
            int fronds = rng.Next(4, 8);
            var bed = Batch(p, rng.Next(3) == 0 ? tips : fern);
            float spin = Range(0, Mathf.PI * 2);
            for (int i = 0; i < fronds; i++)
            {
                float angle = spin + i * Mathf.PI * 2 / fronds;
                var forward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var side = new Vector3(-forward.z, 0, forward.x);
                float length = height * Range(.74f, 1.14f);
                Vector3 At(float t) => p + forward * (t * length) +
                    Vector3.up * (Mathf.Sin(t * 2.52f) * height * .51f + t * height * .19f);
                for (int j = 1; j <= 5; j++)
                {
                    float t = j * .145f;
                    Vector3 node = At(t);
                    float reach = (1 - t) * height * .242f;
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        Vector3 bud = node + side * (reach * sign) + forward * (reach * .44f) - Vector3.up * (reach * .11f);
                        Leaf(bed, node, bud, forward * (reach * .30f));
                    }
                }
                Leaf(bed, At(.78f), At(1f), side * height * .045f);
            }
        }

        void Boulder(Vector3 point, Vector3 scale) =>
            Organic(Batch(point, rng.Next(4) == 0 ? moss : stone), point + Vector3.up * (scale.y * .89f),
                scale, 9, 4);

        public GameObject Gate(Transform parent, Vector3 point, bool rotate)
        {
            var frame = Group(parent, "Root seal gateway", point);
            if (rotate) frame.localRotation = Quaternion.Euler(0, 90, 0);
            var panel = Group(frame, "Closed root seal", Vector3.zero);
            ColliderBox(panel, "Door collision", Vector3.up * 1.49f, new Vector3(2, 2.98f, 1));
            var roots = new Surface();
            for (int i = 0; i < 6; i++)
            {
                float x = - .88f + i * .35f;
                Tube(roots, new[] { new Vector3(x, -.04f, 0), new Vector3(x + Mathf.Sin(i) * .15f, 1.35f, .12f),
                        new Vector3(x, 2.84f, -.05f) }, new[] { .25f, .23f, .20f }, 8, .14f);
            }
            Render(roots, bark, "Interlocked roots", panel);
            return panel.gameObject;
        }

        public GameObject Relic(Transform parent, Vector3 point)
        {
            var marker = Group(parent, "Sealed cache", point);
            var body = new Surface();
            Organic(body, new Vector3(0, .24f, 0), new Vector3(.43f, .24f, .31f), 10, 4);
            Render(body, stone, "Carved cache", marker);
            var rune = new Surface();
            for (int i = 0; i < 6; i++)
            {
                float angle = i * Mathf.PI / 3;
                Vector3 between = new(Mathf.Cos(angle) * .22f, .455f, Mathf.Sin(angle) * .15f);
                Leaf(rune, between, between - new Vector3(between.x, 0, between.z) * .52f,
                    Vector3.Cross(Vector3.up, between - Vector3.up * between.y) * .09f);
            }
            Render(rune, amber, "Cache glyph", marker);
            return marker.gameObject;
        }

        public GameObject Exit(Transform parent, Vector3 point)
        {
            var marker = Group(parent, "Extraction seal", point);
            Seal(Vector3.up * .025f, 1.0f, spirit, 8, marker);
            var keystones = new Surface();
            for (int i = 0; i < 4; i++)
            {
                float angle = (i + .5f) * Mathf.PI / 2;
                var at = new Vector3(Mathf.Cos(angle) * 1.14f, .27f, Mathf.Sin(angle) * 1.14f);
                Organic(keystones, at, new Vector3(.14f, .32f, .16f), 6, 3);
            }
            Render(keystones, stone, "Extraction keystones", marker);
            return marker.gameObject;
        }

        public Transform Collector(Transform parent)
        {
            var figure = Group(parent, "Collector", Vector3.zero);
            var body = new Surface();
            Organic(body, new Vector3(0, 1.63f, 0), new Vector3(.52f, .68f, .28f), 12, 6);
            for (int strip = 0; strip < 9; strip++)
            {
                float angle = strip * Mathf.PI * 2 / 9;
                var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var tangent = Vector3.Cross(radial, Vector3.up);
                float hem = .16f + (strip % 3) * .16f;
                int corner = body.Points.Count;
                body.Vertex(Vector3.up * 1.85f + radial * .34f - tangent * .18f, Vector2.zero);
                body.Vertex(Vector3.up * 1.85f + radial * .34f + tangent * .18f, Vector2.right);
                body.Vertex(Vector3.up * .87f + radial * .44f + tangent * .27f, Vector2.one);
                body.Vertex(Vector3.up * .82f + radial * .49f - tangent * .25f, Vector2.up);
                body.Vertex(Vector3.up * hem + radial * .69f - tangent * .13f, Vector2.one);
                body.Quad(corner, corner + 1, corner + 2, corner + 3);
                body.Face(corner + 3, corner + 2, corner + 4);
            }
            Render(body, collectorCloth, "Torn mantle", figure);

            var mask = new Surface();
            Organic(mask, new Vector3(0, 2.37f, .09f), new Vector3(.30f, .36f, .25f), 10, 5);
            Tube(mask, new[] { new Vector3(0, 2.39f, .26f), new Vector3(0, 2.22f, .40f),
                new Vector3(0, 2.02f, .34f) }, new[] { .15f, .11f, .03f }, 8, .04f);
            var lantern = new Surface();
            Organic(lantern, new Vector3(0, 1.57f, .29f), new Vector3(.095f, .15f, .064f), 8, 4);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 P(float x, float y, float z) => new(side * x, y, z);
                Tube(mask, new[] { P(.22f, 2.48f, .04f), P(.37f, 2.80f, -.04f),
                    P(.59f, 3.03f, -.08f), P(.67f, 3.38f, -.07f) }, new[] { .122f, .093f, .053f, .009f }, 8, .18f);
                Tube(mask, new[] { P(.44f, 2.91f, -.07f), P(.40f, 3.19f, -.16f), P(.48f, 3.32f, -.18f) },
                    new[] { .064f, .038f, .009f }, 7, .12f);
                Tube(mask, new[] { P(.37f, 1.99f, .03f), P(.69f, 1.62f, .03f),
                    P(.78f, 1.17f, .12f), P(.61f, .88f, .31f) }, new[] { .145f, .103f, .087f, .059f }, 8, .15f);
                for (int finger = 0; finger < 3; finger++)
                {
                    float x = .54f + finger * .066f;
                    Tube(mask, new[] { P(x, .94f, .28f), P(x + .04f, .74f, .35f), P(x - .02f, .62f, .43f) },
                        new[] { .046f, .024f, .007f }, 6, .12f);
                }
                Organic(lantern, P(.135f, 2.40f, .318f), new Vector3(.085f, .036f, .033f), 8, 4);
            }
            Render(mask, collectorBone, "Antlers, mask and claws", figure);
            Render(lantern, amber, "Lantern heart and eyes", figure);
            figure.gameObject.SetActive(false);
            return figure;
        }

        void Lantern(Vector3 point, float height, bool major)
        {
            var at = point + Vector3.up * height;
            Tube(Batch(point, bark), new[] { point, point + Vector3.up * (height * .81f), at },
                new[] { .08f, .073f, .034f }, 8, .2f);
            var cage = Batch(point, bronze);
            float radius = major ? .13f : .092f;
            for (int i = 0; i < 4; i++)
            {
                float angle = i * Mathf.PI / 2;
                Vector3 offset = new(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
                Tube(cage, new[] { at - Vector3.up * .13f, at + offset, at + Vector3.up * .13f },
                    new[] { .018f, .016f, .014f }, 5, .15f);
            }
            Organic(Batch(point, amber), at, new Vector3(radius * .72f, .105f, radius * .72f), 8, 4);
        }

        void Seal(Vector3 centre, float radius, Material material, int points, Transform parent = null)
        {
            var lines = parent == null ? Batch(centre, material) : new Surface();
            for (int i = 0; i < points; i++)
            {
                float phase = i * Mathf.PI * 2 / points;
                Vector3 radial = new(Mathf.Cos(phase), 0, Mathf.Sin(phase));
                Vector3 tangent = new(-radial.z, 0, radial.x);
                var at = centre + radial * radius;
                Leaf(lines, at - tangent * .115f, at + tangent * .115f, radial * .022f);
                Leaf(lines, at - radial * .15f, at - radial * .34f, tangent * .022f);
            }
            if (parent != null) Render(lines, material, "Extraction glyph", parent);
        }

        void AddMist()
        {
            var banks = new[]
            {
                new Vector3(23, .31f, -28.8f), new Vector3(26.4f, .25f, -35.9f),
                new Vector3(28.8f, .36f, -32.2f), new Vector3(34, .47f, -28.8f),
                new Vector3(35.2f, .52f, -35.4f), new Vector3(40.1f, .59f, -31.68f),
                new Vector3(44.4f, .53f, -37.32f), new Vector3(51.3f, .7f, -29f),
                new Vector3(55f, .73f, -34.1f), new Vector3(14.3f, .61f, -25.3f),
                new Vector3(23.1f, .7f, -39.9f), new Vector3(36.2f, .61f, -18.3f)
            };
            var mist = Group(root, "Mist banks", Vector3.zero);
            foreach (var point in banks)
            {
                var patch = new Surface();
                float tilt = Range(-.57f, .57f);
                var width = new Vector3(Mathf.Sin(tilt), 0, Mathf.Cos(tilt)) * Range(2.8f, 6.6f);
                var height = Vector3.up * Range(.30f, .61f);
                patch.Vertex(point - width - height, Vector2.zero);
                patch.Vertex(point + width - height, Vector2.right);
                patch.Vertex(point + width + height, Vector2.one);
                patch.Vertex(point - width + height, Vector2.up);
                patch.Quad(0, 1, 2, 3);
                Render(patch, haze, "Ground mist", mist);
            }
        }

        void AddFireflies()
        {
            var swarms = new[]
            {
                new Vector3(18, 1, -33), new Vector3(24.5f, 1.75f, -32.4f), new Vector3(30, 1.4f, -32),
                new Vector3(33, 1.35f, -40), new Vector3(41, 1.05f, -24), new Vector3(8, 1.45f, -19)
            };
            foreach (var at in swarms)
            {
                var swarm = Group(root, "Fireflies", at);
                var ps = swarm.gameObject.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = true;
                main.prewarm = true;
                main.duration = 8;
                main.startLifetime = new ParticleSystem.MinMaxCurve(3.6f, 6.8f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(.05f, .22f);
                main.startSize = new ParticleSystem.MinMaxCurve(.015f, .043f);
                main.maxParticles = 32;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(5.8f, 2.2f, 4.1f);
                var emission = ps.emission;
                emission.rateOverTime = 3.7f;
                var renderer = ps.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = firefly;
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                ps.Play();
            }
        }

        void LightAt(Vector3 point, Color color, float range, float intensity)
        {
            var light = Group(root, "Lantern bounce", point).gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
        }

        Surface Batch(Vector3 p, Material material)
        {
            var key = (Mathf.FloorToInt(p.x / SectorSize), Mathf.FloorToInt(p.z / SectorSize), material);
            if (!batches.TryGetValue(key, out var batch)) batches.Add(key, batch = new Surface());
            return batch;
        }

        void Tube(Surface surface, Vector3[] points, float[] radii, int sides, float grain)
        {
            int start = surface.Points.Count;
            float v = 0;
            float radius = radii[0];
            var variation = new float[sides];
            for (int i = 0; i < sides; i++) variation[i] = Range(1 - grain, 1 + grain);
            for (int row = 0; row < points.Length; row++)
            {
                if (row > 0) v += Vector3.Distance(points[row], points[row - 1]) / 2.2f;
                var axis = (points[Mathf.Min(points.Length - 1, row + 1)] - points[Mathf.Max(row - 1, 0)]).normalized;
                var reference = Mathf.Abs(axis.z) > .96f ? Vector3.right : Vector3.forward;
                var side = Vector3.Cross(axis, reference).normalized;
                var forward = Vector3.Cross(side, axis).normalized;
                for (int i = 0; i <= sides; i++)
                {
                    float angle = i * Mathf.PI * 2 / sides + row * .065f;
                    Vector3 radial = side * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
                    surface.Vertex(points[row] + radial * radii[row] * variation[i % sides],
                        new Vector2(i / (float)sides * Mathf.Max(1, radius * 3f), v));
                    if (row < 1 || i < 1) continue;
                    int current = start + row * (sides + 1) + i;
                    surface.Quad(current - sides - 2, current - 1, current, current - sides - 1);
                }
            }
            for (int i = 1; i < sides - 1; i++)
            {
                surface.Face(start, start + i, start + i + 1);
                int top = start + (points.Length - 1) * (sides + 1);
                surface.Face(top, top + i + 1, top + i);
            }
        }

        void Organic(Surface surface, Vector3 p, Vector3 scale, int sides, int rings)
        {
            int start = surface.Points.Count;
            float spin = Range(0, Mathf.PI * 2);
            for (int row = 0; row <= rings; row++)
            {
                float latitude = Mathf.Lerp(-Mathf.PI / 2 + .014f, Mathf.PI / 2 - .014f, row / (float)rings);
                for (int i = 0; i <= sides; i++)
                {
                    float angle = i % sides * Mathf.PI * 2 / sides + spin + (row % 2) * .26f;
                    float factor = 1 + Mathf.Sin(angle * 5.84f + row * 3.1f + spin) * .13f;
                    var axis = new Vector3(Mathf.Cos(angle) * Mathf.Cos(latitude), Mathf.Sin(latitude),
                        Mathf.Sin(angle) * Mathf.Cos(latitude));
                    var vertex = p + Vector3.Scale(axis * factor, scale);
                    surface.Vertex(vertex, new Vector2(vertex.x * .51f, (vertex.y + vertex.z) * .57f));
                    if (row < 1 || i < 1) continue;
                    int current = start + row * (sides + 1) + i;
                    surface.Quad(current - sides - 2, current - 1, current, current - sides - 1);
                }
            }
        }

        static void Leaf(Surface surface, Vector3 from, Vector3 tip, Vector3 width)
        {
            int start = surface.Points.Count;
            var centre = Vector3.Lerp(from, tip, .47f);
            surface.Vertex(from, Vector2.zero);
            surface.Vertex(centre - width, Vector2.right);
            surface.Vertex(centre + Vector3.up * width.magnitude * .31f, Vector2.up);
            surface.Vertex(tip, Vector2.one);
            surface.Vertex(centre + width, Vector2.right);
            surface.Quad(start, start + 1, start + 3, start + 2);
            surface.Quad(start, start + 2, start + 3, start + 4);
        }

        void Render(Surface surface, Material material, string name, Transform parent = null)
        {
            if (surface.Points.Count == 0) return;
            var mesh = new Mesh { name = name };
            if (surface.Points.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(surface.Points);
            mesh.SetUVs(0, surface.UV);
            mesh.SetTriangles(surface.Faces, 0);
            mesh.RecalculateNormals();
            if (material.IsKeywordEnabled("_NORMALMAP")) mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            generated.Add(mesh);
            var node = Group(parent == null ? root : parent, name, Vector3.zero);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = material == bark || material == stone ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        Material Tint(Material template, string name, int rgb, float smooth, Texture2D texture = null,
            bool twoSided = false, float emission = 0)
        {
            var material = new Material(template) { name = name };
            Color color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smooth);
            if (texture != null) material.mainTexture = texture;
            if (twoSided) material.SetFloat("_Cull", 0);
            if (emission > 0) material.SetColor("_EmissionColor", color * emission);
            generated.Add(material);
            return material;
        }

        static Transform Group(Transform parent, string name, Vector3 position)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            return child;
        }

        static void ColliderBox(Transform parent, string name, Vector3 position, Vector3 size) =>
            Group(parent, name, position).gameObject.AddComponent<BoxCollider>().size = size;

        float Range(float from, float to) => Mathf.Lerp(from, to, (float)rng.NextDouble());

        public void Dispose()
        {
            foreach (var item in generated) Object.Destroy(item);
        }
    }
}
