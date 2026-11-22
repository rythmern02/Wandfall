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
        readonly Transform ward;
        readonly AudioSource wardSound;
        int nextBurst;

        sealed class Burst
        {
            public readonly LineRenderer[] Lines = new LineRenderer[Strokes];
            public AudioSource Sound;
            public double StartedAt;
            public float Lifetime, Width;
            public int Count;
        }

        public SpellEffects(Transform owner, Material light, AudioClip[] castClips)
        {
            clips = castClips;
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
        }

        public void Cast(SpellKind spell, Vector3 origin, Vector3 end, double now, bool local)
        {
            var burst = bursts[nextBurst];
            nextBurst = (nextBurst + 1) % bursts.Length;
            burst.Sound.Stop();
            burst.Sound.transform.position = origin;
            burst.Sound.spatialBlend = local ? 0 : 1;
            burst.Sound.PlayOneShot(clips[(int)spell]);
            burst.StartedAt = now;

            burst.Count = spell == SpellKind.Scatter ? 6 : spell == SpellKind.Beam ? 3 : 2;
            burst.Width = spell == SpellKind.Beam ? .105f : spell == SpellKind.Scatter ? .038f : .046f;
            burst.Lifetime = spell == SpellKind.Beam ? .29f : spell == SpellKind.Scatter ? .35f : .31f;
            var aim = (end - origin).normalized;
            var right = Vector3.Cross(Vector3.up, aim).normalized;
            for (int i = 0; i < burst.Lines.Length; i++)
            {
                var line = burst.Lines[i];
                line.enabled = i < burst.Count;
                if (!line.enabled) continue;
                line.sharedMaterial = glows[(int)spell];
                line.widthMultiplier = burst.Width * (i == 0 ? 1 : .65f);
                line.positionCount = spell == SpellKind.Scatter ? 7 : 13;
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
                            float fan = (i - 2.5f) * .25f * along;
                            point += right * fan + Vector3.up * (.13f * Mathf.Sin(i * 2.5f) * along);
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
            }
        }

        public void Release()
        {
            foreach (var glow in glows) Object.Destroy(glow);
        }
    }
}
