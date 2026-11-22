using UnityEngine;

namespace DeadDrop.Gameplay
{
    sealed class SpellEffects
    {
        const int PoolSize = 8;
        const int Strokes = 6;
        readonly Burst[] bursts = new Burst[PoolSize];
        readonly Material[] glows = new Material[SpellCatalog.Count];
        readonly AudioClip[] clips;
        readonly AudioClip[] voices = new AudioClip[SpellCatalog.Count];
        readonly Transform ward;
        readonly LineRenderer[] moths = new LineRenderer[MothCount];
        readonly Light wardLight;
        const int MothCount = 14;
        readonly AudioSource wardSound;
        int nextBurst;

        sealed class Burst
        {
            public readonly LineRenderer[] Lines = new LineRenderer[Strokes];
            public AudioSource Sound;
            public Light Flash;
            public double StartedAt;
            public float Lifetime, Width;
            public int Count;
        }

        /// castClips: [0..3] synthesized cast sounds by SpellKind; optional [4..7] spoken incantations
        /// (Assets/DeadDrop/Data/Spells/Voice), played on top when present.
        public SpellEffects(Transform owner, Material light, AudioClip[] castClips)
        {
            clips = castClips;
            for (int i = 0; i < voices.Length; i++)
                voices[i] = castClips != null && castClips.Length > SpellCatalog.Count + i ? castClips[SpellCatalog.Count + i] : null;
            for (int i = 0; i < glows.Length; i++)
            {
                var tint = SpellCatalog.Color((SpellKind)i);
                glows[i] = new Material(light);
                glows[i].SetColor("_BaseColor", tint);
                glows[i].SetColor("_EmissionColor", tint * 2.4f);
            }

            for (int i = 0; i < bursts.Length; i++)
            {
                var effect = new GameObject("Cast effect").transform;
                effect.SetParent(owner, false);
                var burst = new Burst { Sound = CreateAudio(effect) };
                // Cast flash at the wand tip (the "muzzle flash"): spell-coloured, ~0.12 s.
                burst.Flash = effect.gameObject.AddComponent<Light>();
                burst.Flash.type = LightType.Point;
                burst.Flash.range = 5;
                burst.Flash.shadows = LightShadows.None;
                burst.Flash.intensity = 0;
                for (int line = 0; line < Strokes; line++)
                {
                    burst.Lines[line] = CreateLine("Spell stroke", effect, glows[0], .035f, true);
                    burst.Lines[line].enabled = false;
                }
                bursts[i] = burst;
            }
            wardSound = CreateAudio(new GameObject("Ward audio").transform);
            wardSound.transform.SetParent(owner, false);
            ward = new GameObject("Ward sigil").transform;
            ward.SetParent(owner, false);
            for (int band = 0; band < 3; band++)
            {
                var ring = CreateLine("Ward ring", ward, glows[(int)SpellKind.Ward], band == 0 ? .023f : .014f, false);
                ring.loop = true;
                ring.positionCount = band == 0 ? 48 : 8;
                ring.transform.localRotation = Quaternion.Euler(band * 51f, band * 61f, band * 31f);
                for (int i = 0; i < ring.positionCount; i++)
                {
                    float angle = Mathf.PI * 2 * i / ring.positionCount;
                    ring.SetPosition(i, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (band == 0 ? 1.04f : .96f));
                }
            }
            // Custos Lucis: a swarm of silver moon-moths circling the caster (original Dead Drop motif).
            for (int i = 0; i < MothCount; i++)
            {
                moths[i] = CreateLine("Moon-moth", ward, glows[(int)SpellKind.Ward], .05f, false);
                moths[i].positionCount = 5;
                moths[i].widthCurve = new AnimationCurve(new Keyframe(0, .2f), new Keyframe(.25f, 1), new Keyframe(.5f, .35f),
                    new Keyframe(.75f, 1), new Keyframe(1, .2f));
            }
            wardLight = new GameObject("Custos Lucis light").AddComponent<Light>();
            wardLight.transform.SetParent(ward, false);
            wardLight.type = LightType.Point;
            wardLight.color = SpellCatalog.Color(SpellKind.Ward);
            wardLight.range = 7;
            wardLight.intensity = 2.2f;
            wardLight.shadows = LightShadows.None;
            ward.gameObject.SetActive(false);
        }

        static LineRenderer CreateLine(string name, Transform parent, Material material, float width, bool worldSpace)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.useWorldSpace = worldSpace;
            return line;
        }

        static AudioSource CreateAudio(Transform at)
        {
            var speaker = at.gameObject.AddComponent<AudioSource>();
            speaker.playOnAwake = false;
            speaker.minDistance = 2;
            speaker.maxDistance = 24;
            speaker.rolloffMode = AudioRolloffMode.Linear;
            speaker.volume = .55f;
            return speaker;
        }

        public void PlayWard(Vector3 origin)
        {
            wardSound.transform.position = origin;
            wardSound.PlayOneShot(clips[(int)SpellKind.Ward]);
            if (voices[(int)SpellKind.Ward] != null) wardSound.PlayOneShot(voices[(int)SpellKind.Ward], 1.6f);
        }

        public void Cast(SpellKind spell, Vector3 origin, Vector3 end, double now, bool local)
        {
            var burst = bursts[nextBurst];
            nextBurst = (nextBurst + 1) % bursts.Length;
            burst.Sound.Stop();
            burst.Sound.transform.position = origin;
            burst.Sound.spatialBlend = local ? 0 : 1;
            burst.Sound.PlayOneShot(clips[(int)spell]);
            if (voices[(int)spell] != null) burst.Sound.PlayOneShot(voices[(int)spell], 1.6f);
            burst.StartedAt = now;
            burst.Flash.transform.position = origin;
            burst.Flash.color = SpellCatalog.Color(spell);
            burst.Flash.intensity = spell == SpellKind.Scatter ? 7 : 5;

            // Torpora: crimson jagged bolt. Mortis Verbum: thick emerald jet with coiling tendrils.
            burst.Count = spell == SpellKind.Scatter ? 5 : spell == SpellKind.Beam ? 3 : 3;
            burst.Width = spell == SpellKind.Beam ? .105f : spell == SpellKind.Scatter ? .12f : .062f;
            burst.Lifetime = spell == SpellKind.Beam ? .29f : spell == SpellKind.Scatter ? .42f : .3f;
            var aim = (end - origin).normalized;
            var right = Vector3.Cross(Vector3.up, aim).normalized;
            for (int i = 0; i < burst.Lines.Length; i++)
            {
                var line = burst.Lines[i];
                line.enabled = i < burst.Count;
                if (!line.enabled) continue;
                line.sharedMaterial = glows[(int)spell];
                line.widthMultiplier = burst.Width * (i == 0 ? 1 : .65f);
                line.positionCount = spell == SpellKind.Scatter ? 17 : 13;
                for (int p = 0; p < line.positionCount; p++)
                {
                    float along = p / (float)(line.positionCount - 1);
                    Vector3 point = Vector3.Lerp(origin, end, along);
                    float envelope = Mathf.Sin(along * Mathf.PI);
                    switch (spell)
                    {
                        case SpellKind.Spark:
                            float jag = Mathf.Sin(p * 13.7f + i * 3.2f) * .18f * envelope;
                            point += right * jag + Vector3.up * (Mathf.Cos(p * 9.3f) * .11f * envelope);
                            break;
                        case SpellKind.Scatter:
                            if (i > 0)
                            {
                                // Tendrils coil around the jet and flare out toward the target (it's short-range).
                                float coil = along * Mathf.PI * 7 + i * Mathf.PI * .5f;
                                float flare = .05f + .11f * along;
                                point += (right * Mathf.Cos(coil) + Vector3.up * Mathf.Sin(coil)) * flare * envelope;
                            }
                            break;
                        case SpellKind.Beam:
                            if (i > 0)
                            {
                                float arc = along * Mathf.PI * 5 + (i - 1) * Mathf.PI;
                                point += (right * Mathf.Cos(arc) + Vector3.up * Mathf.Sin(arc)) * envelope * .19f;
                            }
                            break;
                    }
                    line.SetPosition(p, point);
                }
            }
        }

        public void Update(Vector3 caster, bool shielding, double now)
        {
            foreach (var burst in bursts)
            {
                if (burst.Count == 0) continue;
                float amount = Mathf.Clamp01((float)(now - burst.StartedAt) / burst.Lifetime);
                float flashAge = (float)(now - burst.StartedAt);
                burst.Flash.intensity = flashAge < .12f ? burst.Flash.intensity * (1 - flashAge / .12f) : 0;
                for (int i = 0; i < burst.Count; i++)
                {
                    var line = burst.Lines[i];
                    line.widthMultiplier = (1 - amount * amount) * burst.Width * (i == 0 ? 1 : .65f);
                    line.enabled = amount < 1;
                }
                if (amount >= 1) burst.Count = 0;
            }
            if (ward.gameObject.activeSelf != shielding) ward.gameObject.SetActive(shielding);
            if (shielding)
            {
                ward.SetPositionAndRotation(caster + Vector3.up * .91f, Quaternion.Euler(0, (float)(now * 67 % 360), 0));
                wardLight.intensity = 1.8f + .6f * Mathf.Sin((float)(now * 9));
                for (int i = 0; i < MothCount; i++)
                {
                    // Each moth orbits on its own tilted ring, bobbing and flapping (V-shaped wings).
                    float t = (float)now * (1.1f + .07f * i) + i * 2.399f;
                    float radius = 1.15f + .35f * Mathf.Sin(i * 1.7f);
                    var c = new Vector3(Mathf.Cos(t) * radius, .35f * Mathf.Sin(t * 1.9f + i), Mathf.Sin(t) * radius);
                    var forward = new Vector3(-Mathf.Sin(t), 0, Mathf.Cos(t));
                    var side = Vector3.Cross(Vector3.up, forward);
                    float flap = .06f * Mathf.Sin((float)now * 22 + i);
                    moths[i].SetPosition(0, c + side * .13f + Vector3.up * flap * 1.6f - forward * .03f);
                    moths[i].SetPosition(1, c + side * .065f + Vector3.up * flap + forward * .03f);
                    moths[i].SetPosition(2, c);
                    moths[i].SetPosition(3, c - side * .065f + Vector3.up * flap + forward * .03f);
                    moths[i].SetPosition(4, c - side * .13f + Vector3.up * flap * 1.6f - forward * .03f);
                }
            }
        }

        public void Release()
        {
            foreach (var glow in glows) Object.Destroy(glow);
        }
    }
}
