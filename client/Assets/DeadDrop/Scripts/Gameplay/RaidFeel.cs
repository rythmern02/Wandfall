using System;
using System.Collections.Generic;
using DeadDrop.Chain;
using UnityEngine;
using UnityEngine.UI;

namespace DeadDrop.Gameplay
{
    /// Phase 3 game feel: everything here is presentation driven by confirmed onchain state.
    /// Screen shake, damage flash, haptics, hit markers, damage numbers, kill popups, footsteps,
    /// extraction rings, the 3 s kill-cam and the results / raid-again screen.
    sealed class RaidFeel
    {
        public struct Results
        {
            public string Outcome, Detail;
            public float SecondsAlive;
            public int Kills, Crates;
            public string Extracted, RecordUrl;
            /// Replaces the stat lines (used for spectators who watched without playing).
            public string Body;
            /// The raid is still running: offer to watch the rest of it.
            public bool CanSpectate;
        }

        readonly Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        readonly Transform owner;
        readonly Canvas canvas;
        readonly Image flash;
        readonly Text hitMarker, popup, killcamLabel;
        readonly GameObject resultsPanel;
        readonly Text resultsTitle, resultsBody;
        readonly Action raidAgain, spectate;
        readonly GameObject spectateButton;
        string recordUrl;
        readonly AudioSource ui;
        readonly AudioClip stepClip, hitClip, killClip, hurtClip;
        readonly List<Number> numbers = new();
        readonly Dictionary<string, Tracked> tracked = new();
        readonly Dictionary<string, Steps> steps = new();
        readonly Dictionary<string, LineRenderer> rings = new();
        readonly Material ringMaterial;

        float trauma, flashAmount;
        double hitUntil, popupUntil, killcamUntil = -1;
        Func<Vector3?> killer;
        Vector3 killcamFrom;
        bool killed;

        struct Tracked { public int Vitality, Status; }
        sealed class Steps { public Vector3 Last; public float Travelled; public AudioSource Source; }
        sealed class Number { public TextMesh Text; public Vector3 Origin; public double Born; }

        public bool KillcamActive(double now) => killcamUntil > 0 && now < killcamUntil;
        public bool ResultsVisible => resultsPanel.activeSelf;
        public void HideResults() => resultsPanel.SetActive(false);

        public RaidFeel(Transform owner, Material light, Action raidAgain, Action spectate)
        {
            this.owner = owner;
            this.raidAgain = raidAgain;
            this.spectate = spectate;
            var go = new GameObject("Raid feel", typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(owner, false);
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900);
            scaler.matchWidthOrHeight = .5f;

            flash = Stretch(new GameObject("Damage flash", typeof(Image)), go.transform).GetComponent<Image>();
            flash.sprite = EdgeSprite();
            flash.color = new Color(1, .1f, .08f, 0);
            flash.raycastTarget = false;
            hitMarker = Label(go.transform, "Hit marker", "×", 54, Vector2.zero, new Vector2(80, 80));
            hitMarker.color = Color.clear;
            popup = Label(go.transform, "Kill popup", "", 30, new Vector2(0, 120), new Vector2(900, 60));
            popup.fontStyle = FontStyle.Bold;
            killcamLabel = Label(go.transform, "Kill-cam", "", 28, new Vector2(0, -250), new Vector2(1200, 60));
            killcamLabel.fontStyle = FontStyle.Bold;

            resultsPanel = new GameObject("Results", typeof(Image));
            resultsPanel.transform.SetParent(go.transform, false);
            var rt = (RectTransform)resultsPanel.transform;
            rt.sizeDelta = new Vector2(800, 520);
            resultsPanel.GetComponent<Image>().color = new Color(.035f, .04f, .07f, .94f);
            resultsTitle = Label(resultsPanel.transform, "Results title", "", 44, new Vector2(0, 190), new Vector2(700, 70));
            resultsTitle.fontStyle = FontStyle.Bold;
            resultsBody = Label(resultsPanel.transform, "Results body", "", 24, new Vector2(0, 20), new Vector2(680, 260));
            resultsBody.alignment = TextAnchor.UpperCenter;
            Button(resultsPanel.transform, "RAID AGAIN", new Vector2(-245, -200), new Color(.78f, .86f, 1f), () =>
            {
                resultsPanel.SetActive(false);
                this.raidAgain();
            });
            spectateButton = Button(resultsPanel.transform, "SPECTATE", new Vector2(0, -200), new Color(.3f, .42f, .4f), () =>
            {
                resultsPanel.SetActive(false);
                this.spectate();
            });
            Button(resultsPanel.transform, "RAID RECORD", new Vector2(245, -200), new Color(.2f, .23f, .3f), () =>
            {
                if (!string.IsNullOrEmpty(recordUrl)) Application.OpenURL(recordUrl);
            });
            resultsPanel.SetActive(false);

            ui = owner.gameObject.AddComponent<AudioSource>();
            ui.playOnAwake = false;
            ui.spatialBlend = 0;
            stepClip = Synth("Footstep", .11f, t => Noise(t) * Mathf.Exp(-t * 55) * .9f + Mathf.Sin(t * 520) * Mathf.Exp(-t * 70) * .5f);
            hitClip = Synth("Hit tick", .09f, t => Mathf.Sin(t * 6200) * Mathf.Exp(-t * 60) * .6f + Mathf.Sin(t * 2600) * Mathf.Exp(-t * 45) * .4f);
            killClip = Synth("Kill chime", .5f, t => (Mathf.Sin(t * 2 * Mathf.PI * 660) + Mathf.Sin(t * 2 * Mathf.PI * 990) * .6f) * Mathf.Exp(-t * 7) * .5f);
            hurtClip = Synth("Hurt thump", .22f, t => (Mathf.Sin(t * 2 * Mathf.PI * (110 - t * 200)) + Noise(t) * .5f) * Mathf.Exp(-t * 18) * .8f);
            ringMaterial = new Material(light);
            ringMaterial.SetColor("_BaseColor", new Color(.55f, 1f, .85f));
            ringMaterial.SetColor("_EmissionColor", new Color(.55f, 1f, .85f) * 2.5f);
        }

        // ------------------------------------------------------------------ events from the raid

        /// Local Warden state changed. `damage` is the drop in health + armour since the last update.
        public void ObserveLocal(byte[] state, Func<int, Func<Vector3?>> locate, Func<Vector3?> collector, Vector3 body,
            Func<int, string> name)
        {
            int vitality = state[Layout.PlayerHealth] + state[Layout.PlayerArmour];
            int status = state[Layout.PlayerStatus];
            if (tracked.TryGetValue("local", out var before))
            {
                int damage = before.Vitality - vitality;
                if (damage > 0 && before.Status == 0)
                {
                    trauma = Mathf.Min(1, trauma + .25f + damage / 70f);
                    flashAmount = Mathf.Min(.55f, flashAmount + .18f + damage / 160f);
                    ui.PlayOneShot(hurtClip, .8f);
                    Haptics.Pulse(Mathf.Clamp(25 + damage * 2, 30, 120));
                }
                if (before.Status == 0 && status == 1 && !killed)
                {
                    killed = true;
                    int by = state[Layout.PlayerLastHitBy];
                    int cause = state[Layout.PlayerDeathCause];
                    killer = cause == 3 ? collector : cause == 1 && by != 255 ? locate(by) : null;
                    killcamLabel.text = cause switch
                    {
                        1 => $"TAKEN DOWN BY {name(by)}",
                        2 => "THE STORM CLOSED IN",
                        3 => "THE COLLECTOR CAUGHT YOU",
                        _ => "WARDEN DOWN",
                    };
                    killcamFrom = body;
                    killcamUntil = Time.realtimeSinceStartupAsDouble + 3;
                    trauma = 1;
                    Haptics.Pulse(250);
                }
            }
            tracked["local"] = new Tracked { Vitality = vitality, Status = status };
        }

        /// Another Warden changed. Hits *you* landed get a hit marker, a damage number and kill feedback.
        public void ObserveRemote(string key, byte[] state, Vector3 world, int myIndex)
        {
            int vitality = state[Layout.PlayerHealth] + state[Layout.PlayerArmour];
            int status = state[Layout.PlayerStatus];
            if (tracked.TryGetValue(key, out var before) && myIndex >= 0 && state[Layout.PlayerLastHitBy] == myIndex)
            {
                int damage = before.Vitality - vitality;
                if (damage > 0 && before.Status == 0)
                {
                    hitUntil = Time.realtimeSinceStartupAsDouble + .22;
                    ui.PlayOneShot(hitClip, .7f);
                    SpawnNumber(world + Vector3.up * 2.15f, damage);
                    Haptics.Pulse(18);
                }
                if (before.Status == 0 && status == 1)
                {
                    popup.text = "ELIMINATED";
                    popupUntil = Time.realtimeSinceStartupAsDouble + 1.6;
                    ui.PlayOneShot(killClip, .9f);
                    Haptics.Pulse(60);
                }
            }
            tracked[key] = new Tracked { Vitality = vitality, Status = status };
        }

        public void OnLocalCast(SpellKind spell) => trauma = Mathf.Min(1, trauma + (spell == SpellKind.Scatter ? .22f : .08f));

        public void OnLockOn() => Haptics.Pulse(400);

        /// True while the Collector is locked on to this player: the red screen edge pulses.
        public bool LockedOn { get; set; }
        public void OnLunge() => trauma = Mathf.Min(1, trauma + .5f);

        /// Footsteps from movement. Walking is near-silent for others; sprinting carries ~20 m (PRD).
        public void Step(string key, Vector3 position, bool sprinting, bool local)
        {
            if (!steps.TryGetValue(key, out var s))
            {
                var source = new GameObject("Footsteps " + key).AddComponent<AudioSource>();
                source.transform.SetParent(owner, false);
                source.playOnAwake = false;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 1;
                source.spatialBlend = local ? 0 : 1;
                steps[key] = s = new Steps { Last = position, Source = source };
            }
            var delta = position - s.Last;
            delta.y = 0;
            s.Last = position;
            if (delta.sqrMagnitude > 4) return; // teleport / reconcile
            s.Travelled += delta.magnitude;
            float stride = sprinting ? 1.0f : .78f;
            if (s.Travelled < stride) return;
            s.Travelled = 0;
            s.Source.transform.position = position;
            s.Source.maxDistance = sprinting ? 20 : 4;
            s.Source.pitch = UnityEngine.Random.Range(.88f, 1.08f) * (sprinting ? 1.05f : .95f);
            float volume = local ? (sprinting ? .32f : .14f) : (sprinting ? .9f : .25f);
            s.Source.PlayOneShot(stepClip, volume);
        }

        /// Extraction ring under a Warden: fills over the 5 s channel, visible to everyone nearby.
        public void ExtractRing(string key, Vector3 position, float progress)
        {
            if (!rings.TryGetValue(key, out var ring))
            {
                ring = new GameObject("Extraction ring " + key).AddComponent<LineRenderer>();
                ring.transform.SetParent(owner, false);
                ring.sharedMaterial = ringMaterial;
                ring.widthMultiplier = .09f;
                ring.useWorldSpace = true;
                rings[key] = ring;
            }
            bool show = progress > 0 && progress < 1.05f;
            ring.enabled = show;
            if (!show) return;
            int points = Mathf.Max(2, Mathf.CeilToInt(48 * Mathf.Clamp01(progress)) + 1);
            ring.positionCount = points;
            for (int i = 0; i < points; i++)
            {
                float a = Mathf.PI * 2 * Mathf.Clamp01(progress) * i / (points - 1) - Mathf.PI / 2;
                ring.SetPosition(i, position + new Vector3(Mathf.Cos(a), .06f, Mathf.Sin(a)) * 1.1f);
            }
        }

        public void ShowResults(Results r)
        {
            recordUrl = r.RecordUrl;
            resultsTitle.text = r.Outcome;
            resultsTitle.color = r.Outcome.StartsWith("EXTRACTED", StringComparison.Ordinal) ? new Color(.55f, 1f, .85f) : new Color(1f, .55f, .5f);
            int m = (int)r.SecondsAlive / 60, s = (int)r.SecondsAlive % 60;
            resultsBody.text = r.Body != null ? $"{r.Detail}\n\n{r.Body}"
                : $"{r.Detail}\n\nTIME ALIVE   {m}:{s:00}\nELIMINATIONS   {r.Kills}\nRELICS OPENED   {r.Crates}\n" +
                  $"EXTRACTED WITH   {r.Extracted}";
            spectateButton.SetActive(r.CanSpectate);
            resultsPanel.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
        }

        public void Reset()
        {
            killed = false;
            killcamUntil = -1;
            killer = null;
            tracked.Clear();
            foreach (var r in rings.Values) r.enabled = false;
            resultsPanel.SetActive(false);
            killcamLabel.text = popup.text = "";
            LockedOn = false;
        }

        // ------------------------------------------------------------------ per frame

        /// Shake the camera pivot (after the client placed it) and run the kill-cam.
        public void Apply(Transform pivot, float dt, double now)
        {
            if (KillcamActive(now))
            {
                var target = killer?.Invoke();
                var look = target ?? killcamFrom + Quaternion.Euler(0, (float)(now * 40), 0) * Vector3.forward * 3;
                var mid = Vector3.Lerp(killcamFrom, look, .35f) + Vector3.up * 1.6f;
                var dir = look + Vector3.up * 1.2f - mid;
                pivot.SetPositionAndRotation(Vector3.Lerp(pivot.position, mid, 1 - Mathf.Exp(-dt * 4)),
                    Quaternion.Slerp(pivot.rotation, Quaternion.LookRotation(dir.sqrMagnitude > .01f ? dir : Vector3.forward), 1 - Mathf.Exp(-dt * 5)));
                killcamLabel.enabled = true;
            }
            else killcamLabel.enabled = false;

            trauma = Mathf.Max(0, trauma - dt * 1.6f);
            if (trauma > 0)
            {
                float shake = trauma * trauma;
                float t = (float)now * 28;
                pivot.position += new Vector3(Mathf.PerlinNoise(t, 0) - .5f, Mathf.PerlinNoise(0, t) - .5f, 0) * (.22f * shake);
                pivot.rotation *= Quaternion.Euler(0, 0, (Mathf.PerlinNoise(t, t) - .5f) * 6 * shake);
            }
            flashAmount = Mathf.Max(0, flashAmount - dt * 1.4f);
            float lockEdge = LockedOn ? .45f + .2f * Mathf.Sin((float)now * 9) : 0;
            flash.color = new Color(1, .1f, .08f, Mathf.Max(flashAmount * 1.3f, lockEdge));
            float hit = (float)Math.Max(0, hitUntil - now) / .22f;
            hitMarker.color = new Color(1, 1, 1, hit);
            hitMarker.transform.localScale = Vector3.one * (1 + (1 - hit) * .3f);
            popup.color = new Color(1, .82f, .45f, Mathf.Clamp01((float)(popupUntil - now) * 2));

            var cam = Camera.main;
            for (int i = numbers.Count - 1; i >= 0; i--)
            {
                var n = numbers[i];
                float age = (float)(now - n.Born);
                if (age > .9f) { UnityEngine.Object.Destroy(n.Text.gameObject); numbers.RemoveAt(i); continue; }
                n.Text.transform.position = n.Origin + Vector3.up * age * .9f;
                if (cam) n.Text.transform.rotation = cam.transform.rotation;
                var c = n.Text.color;
                n.Text.color = new Color(c.r, c.g, c.b, 1 - age / .9f);
            }
        }

        void SpawnNumber(Vector3 at, int amount)
        {
            var go = new GameObject("Damage number");
            go.transform.SetParent(owner, false);
            var text = go.AddComponent<TextMesh>();
            text.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            text.text = amount.ToString();
            text.fontSize = 64;
            text.characterSize = .045f;
            text.anchor = TextAnchor.MiddleCenter;
            text.fontStyle = FontStyle.Bold;
            text.color = amount >= 40 ? new Color(1, .35f, .25f) : new Color(1, .95f, .8f);
            numbers.Add(new Number { Text = text, Origin = at + Vector3.up * (numbers.Count * .32f) + UnityEngine.Random.insideUnitSphere * .2f, Born = Time.realtimeSinceStartupAsDouble });
        }

        // ------------------------------------------------------------------ helpers

        static float Noise(float t) => Mathf.PerlinNoise(t * 3100, 7.3f) * 2 - 1;

        static AudioClip Synth(string name, float seconds, Func<float, float> f)
        {
            const int rate = 32000;
            var data = new float[(int)(seconds * rate)];
            for (int i = 0; i < data.Length; i++) data[i] = Mathf.Clamp(f(i / (float)rate), -1, 1);
            var clip = AudioClip.Create(name, data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// Transparent centre, red edges: the damage / lock-on vignette.
        static Sprite EdgeSprite()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x + .5f - size / 2f) / (size / 2f), dy = Mathf.Abs(y + .5f - size / 2f) / (size / 2f);
                    float edge = Mathf.Max(Mathf.Pow(dx, 5), Mathf.Pow(dy, 5)) + .35f * Mathf.Pow(Mathf.Sqrt(dx * dx + dy * dy) / 1.414f, 3);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(edge) * 255));
                }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f));
        }

        static RectTransform Stretch(GameObject go, Transform parent)
        {
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        Text Label(Transform parent, string name, string value, int size, Vector2 position, Vector2 box)
        {
            var go = new GameObject(name, typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = position;
            rt.sizeDelta = box;
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.text = value;
            text.raycastTarget = false;
            return text;
        }

        GameObject Button(Transform parent, string label, Vector2 position, Color color, Action onClick)
        {
            var go = new GameObject(label, typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(230, 70);
            go.GetComponent<Image>().color = color;
            go.GetComponent<Button>().onClick.AddListener(() => onClick());
            var text = Label(go.transform, "Label", label, 22, Vector2.zero, new Vector2(230, 70));
            text.fontStyle = FontStyle.Bold;
            text.color = color.grayscale > .5f ? new Color(.05f, .06f, .1f) : Color.white;
            return go;
        }
    }

    /// Haptic pulses: Android vibrator, browser vibration on WebGL (where supported), no-op elsewhere.
    static class Haptics
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern void DeadDropVibrate(int ms);
#endif
        public static bool Enabled = true;

        public static void Pulse(int milliseconds)
        {
            if (!Enabled) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                vibrator?.Call("vibrate", (long)milliseconds);
            }
            catch (Exception) { Handheld.Vibrate(); }
#elif UNITY_WEBGL && !UNITY_EDITOR
            DeadDropVibrate(milliseconds);
#endif
        }
    }
}
