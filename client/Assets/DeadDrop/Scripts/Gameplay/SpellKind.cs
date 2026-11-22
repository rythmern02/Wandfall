using UnityEngine;

namespace DeadDrop.Gameplay
{
    // Indices 0–2 match the live raid protocol (weapon kinds 0 pistol, 1 shotgun, 2 rifle).
    // Ward is the guardian ability (onchain: the Flashbang item).
    // Names are original Dead Drop incantations (decision D13).
    enum SpellKind { Spark, Scatter, Beam, Ward }

    static class SpellCatalog
    {
        /// Protocol weapon kinds the client understands.
        public const int OffensiveCount = 3;
        /// Spells shown on the spell bar. Kind 2 (rifle) never drops in R0, so it isn't offered.
        public const int SelectableCount = 2;
        public const int Count = 4;

        public static string Name(SpellKind spell) => spell switch
        {
            SpellKind.Spark => "Torpora",
            SpellKind.Scatter => "Mortis Verbum",
            SpellKind.Beam => "Lux Hasta",
            _ => "Custos Lucis",
        };

        /// What each spell does, for tooltips and the tutorial.
        public static string Blurb(SpellKind spell) => spell switch
        {
            SpellKind.Spark => "Crimson stunning bolt. Quick and accurate.",
            SpellKind.Scatter => "Emerald death curse. Devastating up close.",
            SpellKind.Beam => "Golden lance of light.",
            _ => "Silver guardian of moon-moths. Drives the Collector back.",
        };

        public static Color Color(SpellKind spell) => spell switch
        {
            SpellKind.Spark => new Color(1f, .2f, .16f),
            SpellKind.Scatter => new Color(.2f, 1f, .38f),
            SpellKind.Beam => new Color(1f, .82f, .35f),
            _ => new Color(.86f, .93f, 1f),
        };
    }
}
