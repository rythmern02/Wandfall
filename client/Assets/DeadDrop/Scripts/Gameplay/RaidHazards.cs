using System;
using DeadDrop.Chain;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadDrop.Gameplay
{
    internal enum CollectorPhase : byte { Asleep, Hunt, LockOn, Lunge, Stunned, Idle }

    internal readonly struct RaidHazards
    {
        public readonly uint Tick, NextShrink, LockStart;
        public readonly int Radius, NextRadius, Shrinks, Target, LockTicks, WarnTicks, TickMs, ExitsOpenTick;
        public readonly Vector2Int Centre, NextCentre, Collector;
        public readonly CollectorPhase Phase;
        public bool Awake => Phase is >= CollectorPhase.Hunt and <= CollectorPhase.Idle;
        public bool ShowNext => NextShrink > Tick && NextShrink - Tick <= WarnTicks && NextRadius > 0;
        public bool ExitsOpen => Tick >= ExitsOpenTick;

        public RaidHazards(byte[] state)
        {
            int storm = Layout.RaidStorm;
            int collector = Layout.RaidCollector;
            int rules = Layout.RaidRules;
            Tick = Layout.U32(state, Layout.RaidTick);
            Centre = Point(state, storm);
            Radius = Layout.I32(state, storm + 8);
            NextCentre = Point(state, storm + 12);
            NextRadius = Layout.I32(state, storm + 20);
            Shrinks = state[storm + 24];
            NextShrink = Layout.U32(state, storm + 25);
            Phase = (CollectorPhase)state[collector];
            Collector = Point(state, collector + 1);
            Target = state[collector + 9];
            LockStart = Layout.U32(state, collector + 14);
            LockTicks = state[rules + Layout.RuleCollectorLockTicks];
            WarnTicks = Layout.U16(state, rules + Layout.RuleStormWarnTicks);
            TickMs = Layout.U16(state, rules + Layout.RuleTickMs);
            ExitsOpenTick = Layout.U16(state, rules + Layout.RuleExitsOpenTick);
        }

        static Vector2Int Point(byte[] state, int offset) =>
            new(Layout.I32(state, offset), Layout.I32(state, offset + 4));

        public bool Outside(Vector2Int position) =>
            Shrinks > 0 && (position - Centre).sqrMagnitude > (long)Radius * Radius;

        public int SecondsUntil(uint tick) => tick > Tick ? Mathf.CeilToInt((tick - Tick) * (TickMs / 1000f)) : 0;
    }

    internal sealed class RaidHazardEffects : IDisposable
    {
        static readonly Color StormColour = new(.45f, .67f, 1f);
        static readonly Color ExitColour = new(.31f, .95f, .72f);
        static readonly Color ThreatColour = new(1f, .26f, .20f);
        readonly WarehouseMap map;
        readonly Transform root, collector;
        readonly LineRenderer[] storm = new LineRenderer[3];
        readonly LineRenderer[] exitRings = new LineRenderer[3], exitBeams = new LineRenderer[3];
        readonly LineRenderer collectorRing;
        readonly Material stormMaterial, exitMaterial, threatMaterial;
        readonly AudioSource heartbeat;
        readonly AudioClip heartClip;
        Vector2Int stormCentre;
        int stormRadius = -1;
        double nextBeat;

        public RaidHazardEffects(Transform owner, WarehouseMap map, Material light)
        {
            this.map = map;
            root = new GameObject("Raid hazard effects").transform;
            root.SetParent(owner, false);
            collector = map.CreateCollector();
            stormMaterial = LitCopy(light, StormColour);
            exitMaterial = LitCopy(light, ExitColour);
            threatMaterial = LitCopy(light, ThreatColour);
            for (int i = 0; i < storm.Length; i++)
                storm[i] = Ring("Storm boundary", stormMaterial, 160, i == 0 ? .13f : .045f, 1f);
            for (int i = 0; i < exitRings.Length; i++)
            {
                exitRings[i] = Ring("Extraction orbit", exitMaterial, 6, .038f, 1f);
                exitBeams[i] = Line("Extraction beacon", exitMaterial, .11f);
                exitBeams[i].positionCount = 2;
                exitBeams[i].widthCurve = AnimationCurve.Linear(0, 1, 1, .08f);
                exitBeams[i].SetPosition(1, Vector3.up * 6.2f);
            }
            collectorRing = Ring("Collector pulse", threatMaterial, 48, .046f, 1f);
            heartbeat = collector.gameObject.AddComponent<AudioSource>();
            heartbeat.playOnAwake = false;
            heartbeat.dopplerLevel = 0;
            // Proximity and stereo direction use the Warden, independent of the shoulder camera.
            heartClip = MakeHeartbeat();
            Hide();
        }

        static Material LitCopy(Material source, Color color)
        {
            var material = new Material(source);
            material.SetColor("_BaseColor", color);
            material.SetColor("_EmissionColor", color * 2f);
            return material;
        }

        LineRenderer Line(string name, Material material, float width)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(root, false);
            line.useWorldSpace = false;
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        LineRenderer Ring(string name, Material material, int sides, float width, float radius)
        {
            var ring = Line(name, material, width);
            ring.loop = true;
            ring.positionCount = sides;
            for (int i = 0; i < sides; i++)
            {
                float angle = i * (2f * Mathf.PI / sides);
                ring.SetPosition(i, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius);
            }
            return ring;
        }

        public void ShowRaid(byte[] state, in RaidHazards hazard, double now)
        {
            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
            if (stormCentre != hazard.Centre || stormRadius != hazard.Radius)
            {
                stormCentre = hazard.Centre;
                stormRadius = hazard.Radius;
                for (int i = 0; i < storm.Length; i++)
                {
                    storm[i].transform.localPosition = WarehouseMap.World(stormCentre) + Vector3.up * (.13f + i * 1.12f);
                    storm[i].enabled = stormRadius > 0;
                    for (int p = 0; p < storm[i].positionCount; p++)
                    {
                        float angle = p * (2f * Mathf.PI / storm[i].positionCount);
                        storm[i].SetPosition(p, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (stormRadius * .01f));
                    }
                }
            }
            for (int slot = 0; slot < exitRings.Length; slot++)
            {
                bool show = map.TryInteractionPoint(state, true, slot, out var point);
                exitRings[slot].enabled = exitBeams[slot].enabled = show;
                if (!show) continue;
                var world = WarehouseMap.World(point);
                exitRings[slot].transform.localPosition = world + Vector3.up * (.84f + .18f * Mathf.Sin((float)now * 2 + slot));
                exitRings[slot].transform.localRotation = Quaternion.Euler(0, (float)now * 30 + slot * 40, 0);
                exitBeams[slot].transform.localPosition = world + Vector3.up * .06f;
            }
        }

        public float ShowCollector(in RaidHazards hazard, Vector2Int player, float yaw, bool targeted, bool listening, double now, float dt)
        {
            collectorRing.enabled = hazard.Awake;
            if (!hazard.Awake)
            {
                collector.gameObject.SetActive(false);
                return 0;
            }
            var publicPosition = WarehouseMap.World(hazard.Collector);
            bool appeared = !collector.gameObject.activeSelf;
            var movement = publicPosition - collector.position;
            movement.y = 0;
            var forward = targeted && (hazard.Phase is CollectorPhase.LockOn or CollectorPhase.Lunge)
                ? WarehouseMap.World(player) - publicPosition : movement;
            if (forward.sqrMagnitude > .0025f)
                collector.rotation = Quaternion.Slerp(collector.rotation, Quaternion.LookRotation(forward), 1 - Mathf.Exp(-dt * 14));
            bool stunned = hazard.Phase == CollectorPhase.Stunned;
            var ground = appeared ? publicPosition : Vector3.Lerp(collector.position, publicPosition, 1 - Mathf.Exp(-dt * 22));
            ground.y = .09f + (stunned ? 0 : .06f * (1f + Mathf.Sin((float)now * 5f)));
            collector.position = ground;
            if (appeared) collector.gameObject.SetActive(true);

            // The ring pulses faster as the Warden approaches.
            Vector2Int delta = hazard.Collector - player;
            float proximity = Mathf.Clamp01(1f - delta.magnitude / 2200f);
            float phase = (float)now * Mathf.Lerp(3, 9, proximity);
            float radius = 1.05f + .24f * (1f + Mathf.Sin(phase));
            collectorRing.transform.localPosition = new Vector3(ground.x, .12f, ground.z);
            collectorRing.transform.localScale = new Vector3(radius, 1, radius);
            if (!listening || stunned || proximity <= 0)
            {
                if (heartbeat.isPlaying) heartbeat.Stop();
                nextBeat = now;
                return proximity;
            }

            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            heartbeat.panStereo = Vector3.Dot(right, WarehouseMap.World(delta).normalized) * .65f;
            heartbeat.volume = Mathf.Lerp(.03f, .66f, proximity * proximity);
            if (now >= nextBeat)
            {
                heartbeat.PlayOneShot(heartClip);
                nextBeat = now + Mathf.Lerp(1.35f, .46f, proximity);
            }
            return proximity;
        }

        static AudioClip MakeHeartbeat()
        {
            const int rate = 24000;
            var samples = new float[rate * 37 / 100];
            for (int i = 0; i < samples.Length; i++)
            {
                float time = i / (float)rate;
                samples[i] = Beat(time, 1f) + Beat(time - .145f, .58f);
            }
            var clip = AudioClip.Create("Collector heartbeat", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;

            static float Beat(float t, float gain)
            {
                if (t < 0 || t > .22f) return 0;
                float envelope = Mathf.Min(t * 160f, 1f) * Mathf.Clamp01((.22f - t) * 20f) * Mathf.Exp(-t * 22f);
                float phase = Mathf.PI * 2f * (76f * t - 65f * t * t);
                return gain * envelope * (.65f * Mathf.Sin(phase) + .20f * Mathf.Sin(phase * 2f));
            }
        }

        public void Hide()
        {
            root.gameObject.SetActive(false);
            collector.gameObject.SetActive(false);
            nextBeat = 0;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(stormMaterial);
            UnityEngine.Object.Destroy(exitMaterial);
            UnityEngine.Object.Destroy(threatMaterial);
            UnityEngine.Object.Destroy(heartClip);
        }
    }
}
