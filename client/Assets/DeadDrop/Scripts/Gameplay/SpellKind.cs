using UnityEngine;

namespace DeadDrop.Gameplay
{
    // Indices 0–2 match the live raid protocol. Ward is a practice ability.
    enum SpellKind { Spark, Scatter, Beam, Ward }

    static class SpellCatalog
    {
        public const int OffensiveCount = 3;
        public const int Count = 4;

        public static string Name(SpellKind spell) => spell switch
        {
            SpellKind.Spark => "Spark Wand",
            SpellKind.Scatter => "Scatter Wand",
            SpellKind.Beam => "Beam Staff",
            _ => "Ward",
        };

        public static Color Color(SpellKind spell) => spell switch
        {
            SpellKind.Spark => new Color(.37f, .96f, 1),
            SpellKind.Scatter => new Color(1, .55f, .18f),
            SpellKind.Beam => new Color(.82f, .45f, 1),
            _ => new Color(.52f, .66f, 1),
        };
    }
}
