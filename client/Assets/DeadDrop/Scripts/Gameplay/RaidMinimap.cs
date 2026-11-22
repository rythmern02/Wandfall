using UnityEngine;
using UnityEngine.UI;

namespace DeadDrop.Gameplay
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class RaidMinimap : MaskableGraphic
    {
        static readonly Color32 Safe = new(128, 192, 255, 255);
        static readonly Color32 Next = new(238, 192, 116, 255);
        static readonly Color32 Exit = new(95, 247, 195, 255);
        static readonly Color32 Collector = new(255, 103, 87, 255);
        static readonly Color32 White = new(245, 250, 240, 255);
        static readonly Color32 Interior = new(10, 22, 29, 255);
        readonly Vector2Int[] exits = new Vector2Int[3];
        WarehouseMap map;
        RaidHazards hazard;
        Vector2Int player;
        int exitCount;
        float yaw;

        public void Show(WarehouseMap map, byte[] state, in RaidHazards hazard, Vector2Int player, float yaw)
        {
            this.map = map;
            this.hazard = hazard;
            this.player = player;
            this.yaw = yaw;
            exitCount = 0;
            for (int slot = 0; slot < exits.Length; slot++)
                if (map.TryInteractionPoint(state, true, slot, out var point)) exits[exitCount++] = point;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (map == null) return;
            Rect rect = GetPixelAdjustedRect();
            var size = map.SizeCm;
            var scale = new Vector2(rect.width / size.x, rect.height / size.y);
            Vector2 Plot(Vector2Int p) => new(rect.xMin + p.x * scale.x, rect.yMax - p.y * scale.y);
            Vector2 Bounded(Vector2Int p) => new(Mathf.Clamp(Plot(p).x, rect.xMin + 5, rect.xMax - 5),
                Mathf.Clamp(Plot(p).y, rect.yMin + 5, rect.yMax - 5));

            if (hazard.Radius > 0) Circle(mesh, Plot(hazard.Centre), hazard.Radius * scale, 1.25f, Safe, false);
            if (hazard.ShowNext) Circle(mesh, Plot(hazard.NextCentre), hazard.NextRadius * scale, 1.2f, Next, true);
            for (int i = 0; i < exitCount; i++)
            {
                var at = Bounded(exits[i]);
                Diamond(mesh, at, 5.5f, Exit);
                Diamond(mesh, at, 2.6f, Interior);
            }
            if (hazard.Awake) Diamond(mesh, Bounded(hazard.Collector), 4.3f, Collector);

            var origin = Bounded(player);
            var direction = new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));
            var side = new Vector2(direction.y, -direction.x);
            Triangle(mesh, origin + direction * 6, origin - direction * 4 + side * 4, origin - direction * 4 - side * 4, White);
        }

        static void Circle(VertexHelper mesh, Vector2 centre, Vector2 radii, float width, Color32 tint, bool dashed)
        {
            const int segments = 64;
            Vector2 At(int i)
            {
                float angle = i * (2f * Mathf.PI / segments);
                return centre + new Vector2(radii.x * Mathf.Cos(angle), radii.y * Mathf.Sin(angle));
            }
            for (int i = 0; i < segments; i += dashed ? 2 : 1)
            {
                Vector2 a = At(i), b = At(i + 1);
                var perpendicular = new Vector2(a.y - b.y, b.x - a.x).normalized * (.5f * width);
                Quad(mesh, a - perpendicular, a + perpendicular, b + perpendicular, b - perpendicular, tint);
            }
        }

        static void Diamond(VertexHelper mesh, Vector2 p, float radius, Color32 tint) =>
            Quad(mesh, p + Vector2.up * radius, p + Vector2.right * radius, p - Vector2.up * radius,
                p - Vector2.right * radius, tint);

        static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color32 tint)
        {
            int offset = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddTriangle(offset, offset + 1, offset + 2);
        }

        static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
        {
            int offset = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(offset, offset + 1, offset + 2);
            mesh.AddTriangle(offset, offset + 2, offset + 3);
        }
    }
}
