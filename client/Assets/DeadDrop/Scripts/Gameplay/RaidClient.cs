using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DeadDrop.Chain;
using Solana.Unity.Wallet;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace DeadDrop.Gameplay
{
    public sealed partial class RaidClient : MonoBehaviour
    {
        [SerializeField] WarehouseMap map;
        [SerializeField] Transform pivot;
        [SerializeField] CinemachineCamera rig;
        [SerializeField] GameObject operatorModel;
        [SerializeField] RuntimeAnimatorController operatorController;
        [SerializeField] Material spellLight;

        [SerializeField] AudioClip[] spellSounds;
        Light lobbyPortraitLight;

        static readonly float[] PracticeRanges = { 12, 6, 18 };
        static readonly float[] PracticeCooldowns = { .35f, 1f, .15f };
        const double InteractionAckSeconds = 6;
        int practiceSpell, visibleLoadout = -1, visibleSpell = -1;
        int interactionSlot = -1;
        bool extracting, finishing, extracted;
        uint previousChannelTick;
        double interactionDeadline;
        string interactionResult;
        double interactionResultUntil;
        static readonly float AimAssistCos = Mathf.Cos(5 * Mathf.Deg2Rad);

        readonly Dictionary<string, Actor> remotes = new();
        readonly List<InputFrame> pending = new();
        RaidNet net;
        RaidOverlay overlay;
        Actor local;
        SpellEffects spellEffects;
        RaidHazardEffects hazardEffects;
        RaidHazards hazards;
        byte[] raidState, casterState;
        double nextCast, nextFocus, wardUntil;
        bool wardUsed;
        Vector2Int position, serverPosition;
        Vector2 partial;
        Vector3 correction;
        ulong sent, acknowledged;
        double tickMs, lastTick;
        int walkPerTick, sprintPerTick;
        bool preview, waiting, live, alive;
        float yaw = 90, pitch = 10;
        int moveFinger = -1, aimFinger = -1;
        Vector2 touchOrigin;
        bool touchMovement;
        public Vector2 Stick { get; private set; }
        public bool TouchMovement => touchMovement;
        public bool Playing => preview || live;

        struct InputFrame
        {
            public ulong Counter;
            public Vector2Int Delta;
            public double SentAt;
        }

        sealed class Actor
        {
            struct Sample
            {
                public double Time;
                public Vector3 Position;
                public Quaternion Rotation;
            }

            static readonly int Idle = Animator.StringToHash("Base Layer.Idle_Neutral");
            static readonly int Walk = Animator.StringToHash("Base Layer.Walk");
            static readonly int Run = Animator.StringToHash("Base Layer.Run");
            static readonly int StrideRate = Animator.StringToHash("StrideRate");
            static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

            readonly Transform root;
            readonly Animator animator;
            readonly SpellGesture gesture;
            uint lastCastTick;
            bool hasCastBaseline;
            readonly List<Sample> samples = new();
            TextMesh nameplate;
            Vector3 velocity;
            int animationState = Idle;
            public Vector3 Position => root.position;
            public bool Active => root.gameObject.activeSelf;

            public Actor(GameObject model, RuntimeAnimatorController controller, Transform parent, bool local)
            {
                var figure = Instantiate(model, parent, false);
                figure.name = local ? "Local operator" : "Remote operator";
                root = figure.transform;
                animator = figure.GetComponent<Animator>();
                if (animator == null) animator = figure.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                gesture = figure.AddComponent<SpellGesture>();
                gesture.Bind();

                if (!local)
                {
                    var tint = new MaterialPropertyBlock();
                    tint.SetColor(BaseColor, new Color32(97, 52, 85, 255));
                    foreach (var renderer in figure.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        var materials = renderer.sharedMaterials;
                        for (int i = 0; i < materials.Length; i++)
                            if (materials[i].name == "Midnight Twill") renderer.SetPropertyBlock(tint, i);
                    }
                }
            }

            public void Cast(SpellKind spell) => gesture.Cast(spell);

            public void Release() => Destroy(root.gameObject);

            /// Floating name over a remote Warden; bots are tagged BOT (PRD F17).
            public void Label(string text, bool bot)
            {
                if (nameplate == null)
                {
                    var go = new GameObject("Nameplate");
                    go.transform.SetParent(root, false);
                    go.transform.localPosition = Vector3.up * 2.18f;
                    nameplate = go.AddComponent<TextMesh>();
                    var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    nameplate.font = font;
                    go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                    nameplate.fontSize = 48;
                    nameplate.characterSize = .02f;
                    nameplate.anchor = TextAnchor.MiddleCenter;
                    nameplate.fontStyle = FontStyle.Bold;
                }
                if (nameplate.text != text) nameplate.text = text;
                nameplate.color = bot ? new Color(1f, .78f, .38f) : new Color(.9f, .94f, 1f);
            }

            public bool ObserveCast(uint tick)
            {
                bool advanced = hasCastBaseline && tick > lastCastTick;
                lastCastTick = Math.Max(tick, lastCastTick);
                hasCastBaseline = true;
                return advanced;
            }

            public void Show(bool show)
            {
                if (!show) samples.Clear();
                root.gameObject.SetActive(show);
            }

            public void Pose(Vector3 point, Quaternion rotation, bool teleport = false)
            {
                float dt = Time.unscaledDeltaTime;
                var measured = dt > 0 ? Vector3.ClampMagnitude((point - root.position) / dt, 8) : Vector3.zero;
                velocity = teleport ? Vector3.zero : Vector3.Lerp(velocity, measured, 1 - Mathf.Exp(-dt * 12));

                // Free Fire-style facing: the body turns toward where it's moving, and snaps to the aim
                // while casting. The authoritative aim (rotation) still drives spells and the camera.
                float speed = velocity.magnitude;
                bool casting = Time.realtimeSinceStartupAsDouble - gesture.LastCast < .7;
                var facing = rotation;
                var flat = new Vector3(velocity.x, 0, velocity.z);
                if (speed > .6f && !casting && flat.sqrMagnitude > .01f) facing = Quaternion.LookRotation(flat);
                var turned = teleport ? facing : Quaternion.Slerp(root.rotation, facing, 1 - Mathf.Exp(-dt * (casting ? 20 : 11)));
                root.SetPositionAndRotation(point, turned);

                int next = Idle;
                if (speed > .18f) next = speed > (animationState == Run ? 4.4f : 4.8f) ? Run : Walk;
                animator.SetFloat(StrideRate, Mathf.Clamp(speed / (next == Walk ? 4 : 6), .45f, 1.3f));
                if (next == animationState) return;
                animationState = next;
                if (teleport) animator.Play(next, 0, 0);
                else animator.CrossFadeInFixedTime(next, .14f, 0);
            }

            public void Push(Vector3 point, Quaternion rotation, double now)
            {
                samples.Add(new Sample { Time = now, Position = point, Rotation = rotation });
                if (samples.Count == 1) Pose(point, rotation, true);
                if (samples.Count > 16) samples.RemoveAt(0);
            }

            public void Interpolate(double now)
            {
                if (samples.Count == 0) return;
                double time = now - .1;
                while (samples.Count > 2 && samples[1].Time <= time) samples.RemoveAt(0);
                var a = samples[0];
                var b = samples.Count > 1 ? samples[1] : a;
                float fraction = b.Time > a.Time ? Mathf.Clamp01((float)((time - a.Time) / (b.Time - a.Time))) : 0;
                Pose(Vector3.Lerp(a.Position, b.Position, fraction), Quaternion.Slerp(a.Rotation, b.Rotation, fraction));
                if (nameplate != null && Camera.main is { } cam) nameplate.transform.rotation = cam.transform.rotation;
            }

            public void ShowLabel(bool show)
            {
                if (nameplate != null) nameplate.gameObject.SetActive(show);
            }

            /// Bigger, higher name tags for the overview camera.
            public void LabelScale(float scale)
            {
                if (nameplate == null) return;
                nameplate.transform.localScale = Vector3.one * scale;
                nameplate.transform.localPosition = Vector3.up * (2.18f + (scale - 1) * .6f);
            }

            /// The authoritative aim, for the spectator camera.
            public Quaternion Aim => samples.Count > 0 ? samples[samples.Count - 1].Rotation : root.rotation;
        }

        public void Configure(WarehouseMap warehouse, Transform shoulderPivot, CinemachineCamera cameraRig,
            GameObject model, RuntimeAnimatorController controller, Material spellMaterial, AudioClip[] castSounds)
        {
            map = warehouse;
            pivot = shoulderPivot;
            rig = cameraRig;
            operatorModel = model;
            operatorController = controller;
            spellLight = spellMaterial;
            spellSounds = castSounds;
        }

        void OnEnable() => EnhancedTouchSupport.Enable();

        void Start()
        {
            Application.targetFrameRate = 60;
#if UNITY_ANDROID && !UNITY_EDITOR
            // The Android emulator washes out the grove when the camera runs the full volume stack.
            var camera = Camera.main;
            if (camera != null && camera.TryGetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(
                out var cameraData))
                cameraData.renderPostProcessing = false;
#endif
            overlay = new RaidOverlay(transform, map, JoinRaid, StartPreview, Cast, CastWard, SelectSpell, Interact,
                SelectItem, () => ApplyBagItem(false), () => ApplyBagItem(true), () => Focus(false));
            spellEffects = new SpellEffects(transform, spellLight, spellSounds);
            feel = new RaidFeel(transform, spellLight, RaidAgain, StartSpectating);
            overlay.AddLobbyOptions(JoinCode, WatchCode);
            overlay.BindSpectator(() => CycleSpectate(-1), () => CycleSpectate(1), SpectateOverview, LeaveSpectating);
            hazardEffects = new RaidHazardEffects(transform, map, spellLight);
            local = new Actor(operatorModel, operatorController, transform, true);
            lobbyPortraitLight = new GameObject("Warden portrait light").AddComponent<Light>();
            lobbyPortraitLight.transform.SetParent(transform, false);
            lobbyPortraitLight.type = LightType.Point;
            lobbyPortraitLight.color = new Color32(156, 186, 255, 255);
            lobbyPortraitLight.range = 3.3f;
            lobbyPortraitLight.intensity = 1.25f;
            position = map.PreviewSpawn;
            PlaceLocal(position, true);
            ReadLaunchLink(Application.absoluteURL);
            Application.deepLinkActivated += ReadLaunchLink;
        }

        void StartPreview()
        {
            if (waiting || live) return;
            preview = true;
            alive = true;
            wardUsed = false;
            wardUntil = 0;
            nextCast = 0;
            practiceSpell = 0;
            RefreshLoadout();
            position = map.PreviewSpawn;
            yaw = 90;
            pitch = 10;
            PlaceLocal(position, true);
            tickMs = 50;
            walkPerTick = 20;
            sprintPerTick = 30;
            partial = Vector2.zero;
            lastTick = Time.realtimeSinceStartupAsDouble;
            overlay.SetPlaying(true);
            overlay.SetRaidReadout(false);
            overlay.SetStatus("MOONROOT GROVE  /  PRACTICE");
            LockCursor();
        }

        void JoinRaid() => JoinRaid(null, false);

        void JoinRaid(ulong? code, bool watch)
        {
            if (waiting || live) return;
            waiting = true;
            watching = watch;
            overlay.SetBusy(true);
            overlay.SetLobbyInfo("");
            net?.Dispose();
            net = new RaidNet();
            net.Status += overlay.SetStatus;
            net.RaidChanged += OnRaid;
            net.PlayerChanged += OnPlayer;
            net.BagChanged += OnBag;
            net.LogChanged += state => killLog = state;
            net.LobbyChanged += OnLobby;
            net.LobbyClosed += OnLobbyClosed;
            JoinAsync(code, watch).Forget();
        }

        async UniTaskVoid JoinAsync(ulong? code, bool watch)
        {
            try
            {
                if (watch) await net.Watch(code);
                else await net.Join(code);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (!this) return;
                overlay.SetStatus(e.Message);
                overlay.SetBusy(false);
                waiting = false;
                watching = false;
                net.Dispose();
                net = null;
            }
        }

        void OnRaid(byte[] state)
        {
            if (state[Layout.RaidState] != (byte)RaidState.Live)
            {
                waiting = true;
                live = false;
                alive = false;
                overlay.SetPlaying(false);
                hazardEffects.Hide();
                ClearRaidItems();
                overlay.SetBusy(true);
                bool escaped = extracted || (casterState != null && state.Length > Layout.RaidExtractedMask &&
                    (state[Layout.RaidExtractedMask] & (1 << casterState[Layout.PlayerIndex])) != 0);
                extracted = escaped;
                raidState = state;
                overlay.SetStatus(escaped ? "EXTRACTED  /  RAID COMPLETE" : "RAID COMPLETE");
                Cursor.lockState = CursorLockMode.None;
                EndSpectatorView();
                ShowResults(true);
                if (feel.ResultsVisible) overlay.HideLobby();
                return;
            }
            raidState = state;
            hazards = new RaidHazards(state);
            map.SetRaidObjects(state);
            UpdateDroppedPouches();
            if (!live)
            {
                tickMs = Layout.U16(state, Layout.RaidRules + Layout.RuleTickMs);
                walkPerTick = (int)(Layout.U16(state, Layout.RaidRules + Layout.RuleWalkSpeed) * tickMs / 1000);
                sprintPerTick = (int)(Layout.U16(state, Layout.RaidRules + Layout.RuleSprintSpeed) * tickMs / 1000);
                live = true;
                lastTick = Time.realtimeSinceStartupAsDouble;
                overlay.SetPlaying(true);
                overlay.SetRaidReadout(true);
                overlay.SetBag("BAG  /  CONNECTING");
                overlay.SetLobbyInfo("");
                if (watching) StartSpectating(overviewFirst: true);
                else LockCursor();
            }
        }

        void OnPlayer(string key, byte[] state)
        {
            bool active = state[Layout.PlayerStatus] == 0;
            var point = new Vector2Int(Layout.I32(state, Layout.PlayerX), Layout.I32(state, Layout.PlayerY));
            if (net.LocalPlayer != null && key == net.LocalPlayer.Key)
            {
                var counter = Layout.U64(state, Layout.PlayerLastCounter);
                if (counter < acknowledged) return;
                casterState = state;
                RefreshLoadout();
                FeelLocal(state);
                if (!alive && active)
                {
                    position = point;
                    float aimX = BitConverter.ToInt16(state, Layout.PlayerAimX);
                    float aimZ = -BitConverter.ToInt16(state, Layout.PlayerAimY);
                    if (aimX != 0 || aimZ != 0) yaw = Mathf.Atan2(aimX, aimZ) * Mathf.Rad2Deg;
                    partial = Vector2.zero;
                    correction = Vector3.zero;
                    sent = counter;
                    PlaceLocal(position, true);
                }
                alive = active;
                acknowledged = counter;
                serverPosition = point;
                pending.RemoveAll(frame => frame.Counter <= acknowledged);
                if (!active)
                {
                    extracted = state[Layout.PlayerStatus] == 2;
                    overlay.SetStatus(extracted ? "EXTRACTED  /  WAITING FOR RAID END" : "WARDEN DOWN");
                    Cursor.lockState = CursorLockMode.None;
                    if (extracted) ShowResults();
                }
                Reconcile();
            }
            else
            {
                ObserveBody(state, point);
                FeelRemote(key, state, point);
                if (!remotes.TryGetValue(key, out var actor))
                    remotes.Add(key, actor = new Actor(operatorModel, operatorController, transform, false));
                bool bot = state[Layout.PlayerIsBot] != 0;
                actor.Label(bot ? $"BOT  ·  WARDEN {state[Layout.PlayerIndex] + 1}" : $"WARDEN {state[Layout.PlayerIndex] + 1}", bot);
                actor.Show(active);
                if (!active) return;
                var aim = new Vector3(BitConverter.ToInt16(state, Layout.PlayerAimX), 0,
                    -BitConverter.ToInt16(state, Layout.PlayerAimY));
                var rotation = aim.sqrMagnitude > 0 ? Quaternion.LookRotation(aim) : Quaternion.identity;
                Vector3 world = WarehouseMap.World(point);
                double receivedAt = Time.realtimeSinceStartupAsDouble;
                actor.Push(world, rotation, receivedAt);
                int equipped = state[Layout.PlayerWeapons + state[Layout.PlayerActive]];
                if (actor.ObserveCast(Layout.U32(state, Layout.PlayerNextFire)) && equipped < SpellCatalog.OffensiveCount &&
                    aim.sqrMagnitude > 0 && raidState != null)
                {
                    var origin = CastOrigin(world, rotation);
                    actor.Cast((SpellKind)equipped);
                    var forward = aim.normalized;
                    spellEffects.Cast((SpellKind)equipped, origin, TraceEnd(origin, forward, SpellRange(equipped)), receivedAt, false);
                }
            }
        }

        void Reconcile()
        {
            var confirmed = serverPosition;
            foreach (var input in pending) confirmed = map.Slide(confirmed, input.Delta);
            if ((confirmed - position).sqrMagnitude <= 900) return;
            correction = Vector3.ClampMagnitude(correction + WarehouseMap.World(position - confirmed), .75f);
            position = confirmed;
        }

        void Update()
        {
            net?.Pump();
            if (!Playing)
            {
                spellEffects?.Update(Vector3.zero, false, Time.realtimeSinceStartupAsDouble);
                return;
            }

            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                Cursor.lockState = CursorLockMode.None;
                bagCursor = false;
                if (preview)
                {
                    preview = false;
                    overlay.SetPlaying(false);
                    overlay.SetStatus("FREE PLAY  /  DEVNET");
                    position = map.PreviewSpawn;
                    correction = Vector3.zero;
                    PlaceLocal(position, true);
                    return;
                }
            }
            if (live && alive && Keyboard.current?.bKey.wasPressedThisFrame == true)
            {
                bagCursor = !bagCursor;
                if (bagCursor) Cursor.lockState = CursorLockMode.None;
                else LockCursor();
            }
            if (!Application.isMobilePlatform && !bagCursor && !spectating && Mouse.current?.leftButton.wasPressedThisFrame == true)
                LockCursor();

            ReadControls(out var move, out var look, out bool sprint);
            yaw = Mathf.Repeat(yaw + look.x, 360);
            pitch = Mathf.Clamp(pitch - look.y, -20, 53);
            bool ready = alive && (preview || net.Connected);
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            double now = Time.realtimeSinceStartupAsDouble;
            if (Keyboard.current?.qKey.wasPressedThisFrame == true) CastWard();
            if (Keyboard.current is { } keys)
            {
                if (keys.rKey.wasPressedThisFrame) Focus(false);
                if (keys.eKey.wasPressedThisFrame) Interact();
                if (keys.digit1Key.wasPressedThisFrame) SelectSpell(0);
                if (keys.digit2Key.wasPressedThisFrame) SelectSpell(1);
                if (keys.tabKey.wasPressedThisFrame)
                {
                    if (preview) SelectSpell((practiceSpell + 1) % SpellCatalog.SelectableCount);
                    else Focus(true);
                }
            }
            if (!Application.isMobilePlatform && Cursor.lockState == CursorLockMode.Locked &&
                !bagCursor && Mouse.current?.leftButton.isPressed == true) Cast();
            overlay.SetWard(preview, wardUsed, wardUntil - now);
            UpdateInteraction(now);
            spellEffects.Update(local.Position, preview && now < wardUntil, now);
            if (ready)
            {
                var heading = Quaternion.Euler(0, yaw, 0) * new Vector3(move.x, 0, move.y);
                float speed = (sprint ? sprintPerTick : walkPerTick) * (float)(1000 / tickMs);
                partial += new Vector2(heading.x, -heading.z) * (speed * dt);
            }

            double interval = tickMs / 1000;
            if (interval > 0 && now - lastTick >= interval)
            {
                lastTick += interval;
                if (now - lastTick >= interval) lastTick = now;
                if (ready)
                {
                    // Bound each request to one configured movement tick. Keep sub-centimetre input for the next frame.
                    Vector2 bounded = Vector2.ClampMagnitude(partial, sprint ? sprintPerTick : walkPerTick);
                    var delta = Round(bounded);
                    var aim = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                    if (preview || net.TrySend(sent + 1, delta, sprint, Round(new Vector2(aim.x, -aim.z) * 100)))
                    {
                        position = map.Slide(position, delta);
                        partial = Vector2.ClampMagnitude(partial - delta, sprint ? sprintPerTick : walkPerTick);
                        if (!preview) pending.Add(new InputFrame { Counter = ++sent, Delta = delta, SentAt = now });
                    }
                }
                else partial = Vector2.zero;
            }

            if (live)
            {
                UpdateHazards(now, dt, ready);
                UpdateRaidItems(now);
                if (pending.RemoveAll(frame => now - frame.SentAt > 1) > 0) Reconcile();
                foreach (var remote in remotes.Values) remote.Interpolate(now);
                if (alive) overlay.SetStatus(ready ? "PRIVATE ROLLUP  /  LIVE" : "PRIVATE ROLLUP  /  RECONNECTING");
                else if (watching || spectating) overlay.SetStatus(net.Receiving ? $"RAID #{net.RaidId}  /  SPECTATING" : "PRIVATE ROLLUP  /  RECONNECTING");
            }
            correction *= Mathf.Exp(-dt * 14);
            PlaceLocal(map.Slide(position, Round(partial)), false);
            if (spectating) SpectatorFrame(dt, now);
            FeelFrame(sprint, dt, now);
            overlay.SetStick(touchMovement, Stick);
        }

        void UpdateHazards(double now, float dt, bool connected)
        {
            FeelHazards();
            hazardEffects.ShowRaid(raidState, hazards, now);
            bool targeted = alive && casterState != null && hazards.Awake && hazards.Target == casterState[Layout.PlayerIndex];
            float proximity = hazardEffects.ShowCollector(hazards, position, yaw, targeted, connected, now, dt);
            if (casterState == null) return;
            overlay.ShowRoute(map, raidState, hazards, position, yaw);
            if (!connected)
            {
                overlay.SetWarning(null, false, 0);
                return;
            }

            if (targeted && (hazards.Phase is CollectorPhase.LockOn or CollectorPhase.Lunge))
            {
                string direction = CollectorDirection();
                bool lunging = hazards.Phase == CollectorPhase.Lunge;
                int seconds = hazards.SecondsUntil(hazards.LockStart + (uint)hazards.LockTicks);
                overlay.SetWarning(lunging ? $"COLLECTOR LUNGE  /  {direction}"
                    : $"COLLECTOR LOCK  /  {direction}  /  {seconds}s", true, .85f);
            }
            else if (hazards.Outside(serverPosition))
                overlay.SetWarning("OUTSIDE THE STORM CIRCLE", true, .28f);
            else if (targeted && hazards.Phase == CollectorPhase.Hunt)
                overlay.SetWarning($"COLLECTOR HUNTING YOU  /  {CollectorDirection()}", true, .36f + .2f * proximity);
            else if (hazards.ShowNext)
                overlay.SetWarning($"STORM SHIFT IN {hazards.SecondsUntil(hazards.NextShrink)}s", false, 0);
            else if (proximity > .62f && hazards.Phase != CollectorPhase.Stunned)
                overlay.SetWarning($"COLLECTOR NEARBY  /  {CollectorDirection()}", false, 0);
            else overlay.SetWarning(null, false, 0);
        }

        string CollectorDirection()
        {
            Vector3 forward = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            float angle = Vector3.SignedAngle(forward, WarehouseMap.World(hazards.Collector - position), Vector3.up);
            if (Mathf.Abs(angle) < 45) return "AHEAD";
            if (Mathf.Abs(angle) > 135) return "BEHIND";
            return angle < 0 ? "LEFT" : "RIGHT";
        }

        void CastWard()
        {
            if (!preview || wardUsed) return;
            wardUsed = true;
            wardUntil = Time.realtimeSinceStartupAsDouble + 6;
            local.Cast(SpellKind.Ward);
            spellEffects.PlayWard(local.Position);
        }

        void OnBag(byte[] data)
        {
            bool changed = bagState == null || !data.AsSpan().SequenceEqual(bagState);
            bagState = data;
            if (changed) bagActionDeadline = 0;
            bool points = raidState != null && raidState[Layout.RaidPointsMode] != 0;
            int occupied = 0;
            for (int slot = 0; slot < Layout.BagSlots; slot++)
            {
                int offset = Layout.BagItems + slot * Layout.ItemSize;
                if (data[offset] != 0) occupied++;
                string label = data[offset] switch
                {
                    1 => points ? $"{Layout.U64(data, offset + 2)} pts"
                        : $"{Layout.U64(data, offset + 2) / 1_000_000m:0.##} loot",
                    2 => "Flash",
                    3 => "Armour",
                    4 => "Heal",
                    _ => "—",
                };
                overlay.SetBagItem(slot, label);
            }
            overlay.SetBag($"BAG   {occupied} / {Layout.BagSlots}");
        }

        int InteractionRadius(bool exit) => Layout.U16(raidState,
            Layout.RaidRules + (exit ? Layout.RuleExitRadiusCm : Layout.RuleInteractCm));

        int NearbyInteraction(out bool exit)
        {
            int slot = map.FindInteraction(raidState, serverPosition, true, InteractionRadius(true));
            exit = slot >= 0;
            return exit ? slot : map.FindInteraction(raidState, serverPosition, false, InteractionRadius(false));
        }

        void Interact()
        {
            if (!live || !alive || !net.Connected || casterState == null || interactionSlot >= 0) return;
            int slot = NearbyInteraction(out bool exit);
            if (slot < 0)
            {
                InteractWithNearbyUtility();
                return;
            }
            if (!net.TryStartInteraction(exit, (byte)slot)) return;
            extracting = exit;
            interactionSlot = slot;
            previousChannelTick = Layout.U32(casterState, exit ? Layout.PlayerExtractStart : Layout.PlayerOpenStart);
            interactionDeadline = Time.realtimeSinceStartupAsDouble + InteractionAckSeconds;
            interactionResult = null;
            finishing = false;
        }

        byte OverflowPouch()
        {
            if (raidState.Length < Layout.RaidPouches + 16 * Layout.PouchPositionSize) return 0;
            int first = Layout.RaidPouches + casterState[Layout.PlayerIndex] * 2 * Layout.PouchPositionSize;
            int second = first + Layout.PouchPositionSize;
            if (raidState[first + 8] == 0) return 0;
            if (raidState[second + 8] == 0) return 1;

            var firstPoint = new Vector2Int(Layout.I32(raidState, first), Layout.I32(raidState, first + 4));
            var secondPoint = new Vector2Int(Layout.I32(raidState, second), Layout.I32(raidState, second + 4));
            return (serverPosition - firstPoint).sqrMagnitude < (serverPosition - secondPoint).sqrMagnitude
                ? (byte)0 : (byte)1;
        }

        void EndInteraction(string result, double now)
        {
            interactionSlot = -1;
            interactionResult = result;
            interactionResultUntil = now + 1.5;
        }

        void UpdateInteraction(double now)
        {
            if (!live || casterState == null)
            {
                overlay.SetInteraction(null);
                return;
            }
            uint tick = Layout.U32(raidState, Layout.RaidTick);
            int remaining = Math.Max(0, Layout.U16(raidState, Layout.RaidRules + Layout.RuleRaidEndTick) - (int)tick);
            overlay.SetVitals(casterState[Layout.PlayerHealth], casterState[Layout.PlayerArmour],
                (int)Math.Ceiling(remaining * tickMs / 1000));
            if (!alive)
            {
                interactionSlot = -1;
                overlay.SetInteraction(null);
                return;
            }
            if (interactionSlot < 0)
            {
                if (now < interactionResultUntil && interactionResult != null)
                {
                    overlay.SetInteraction(interactionResult);
                    return;
                }
                int slot = NearbyInteraction(out bool exit);
                string key = Application.isMobilePlatform ? "" : "  /  E";
                string prompt = slot < 0 ? NearbyUtility(out _) : exit ? "EXTRACT" : "OPEN RELIC";
                overlay.SetInteraction(prompt == null ? null : prompt + key, net.Connected);
                return;
            }
            if (!map.TryInteractionPoint(raidState, extracting, interactionSlot, out var point))
            {
                int openedBy = Layout.RaidCrates + interactionSlot * 3 + 2;
                EndInteraction(!extracting && raidState[openedBy] == casterState[Layout.PlayerIndex]
                    ? "RELIC OPENED" : "RELIC TAKEN", now);
                return;
            }
            if (!WarehouseMap.InRange(serverPosition, point, InteractionRadius(extracting) + (extracting ? 30 : 50)))
            {
                EndInteraction("MOVED OUT OF RANGE", now);
                return;
            }

            uint start = Layout.U32(casterState, extracting ? Layout.PlayerExtractStart : Layout.PlayerOpenStart);
            int slotOnChain = casterState[extracting ? Layout.PlayerExtractExit : Layout.PlayerOpening];
            bool started = slotOnChain == interactionSlot && start != previousChannelTick;
            if ((!started || finishing) && now >= interactionDeadline)
            {
                EndInteraction("ACTION UNCONFIRMED  /  TRY AGAIN", now);
                return;
            }
            uint damage = Layout.U32(casterState, Layout.PlayerLastDamageTick);
            if (started && damage != 0 && damage >= start)
            {
                EndInteraction("INTERRUPTED BY DAMAGE", now);
                return;
            }
            int duration = raidState[Layout.RaidRules + (extracting ? Layout.RuleExtractTicks : Layout.RuleCrateOpenTicks)];
            int elapsed = started && tick >= start ? (int)(tick - start) : 0;
            if (started && elapsed >= duration && !finishing && net.TryFinishInteraction(extracting, OverflowPouch()))
            {
                finishing = true;
                interactionDeadline = now + InteractionAckSeconds;
            }
            int seconds = (int)Math.Ceiling(Math.Max(0, duration - elapsed) * tickMs / 1000);
            string phase = extracting ? "EXTRACTING" : "OPENING RELIC";
            overlay.SetInteraction(!started || finishing ? "CONFIRMING…" : $"{phase}  /  {seconds}s",
                false, finishing ? 1 : elapsed / (float)Math.Max(1, duration));
        }

        void SelectSpell(int spell)
        {
            if (preview)
            {
                practiceSpell = spell;
                RefreshLoadout();
            }
            else if (live && casterState != null)
            {
                int other = 1 - casterState[Layout.PlayerActive];
                if (casterState[Layout.PlayerWeapons + other] == spell) Focus(true);
            }
        }

        void RefreshLoadout()
        {
            int mask = (1 << SpellCatalog.SelectableCount) - 1;
            int selected = practiceSpell;
            int charges = -1;
            bool recharging = false;
            if (!preview)
            {
                if (casterState == null) return;
                mask = 0;
                for (int slot = 0; slot < 2; slot++)
                {
                    int equipped = casterState[Layout.PlayerWeapons + slot];
                    if (equipped < SpellCatalog.SelectableCount) mask |= 1 << equipped;
                }
                int active = casterState[Layout.PlayerActive];
                selected = casterState[Layout.PlayerWeapons + active];
                charges = casterState[Layout.PlayerAmmo + active];
                recharging = casterState[Layout.PlayerReloading] != 0;
            }

            if (mask != visibleLoadout || selected != visibleSpell)
            {
                overlay.SetLoadout(mask, selected);
                visibleLoadout = mask;
                visibleSpell = selected;
            }
            if (selected < SpellCatalog.OffensiveCount)
                overlay.SetSpell(SpellCatalog.Name((SpellKind)selected).ToUpperInvariant(), charges, recharging);
        }

        void Focus(bool swap)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (live && alive && now >= nextFocus && net.TryFocus(swap)) nextFocus = now + .3;
        }

        void Cast()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!Playing || !alive || now < nextCast) return;
            var rotation = Quaternion.Euler(0, yaw, 0);
            var direction = rotation * Vector3.forward;
            var origin = CastOrigin(local.Position, rotation);
            int spell = practiceSpell;
            float range = PracticeRanges[spell];
            string targetKey = null;
            if (live)
            {
                if (casterState == null || raidState == null || !net.Connected) return;
                int slot = casterState[Layout.PlayerActive];
                spell = casterState[Layout.PlayerWeapons + slot];
                if (spell >= SpellCatalog.OffensiveCount || casterState[Layout.PlayerAmmo + slot] == 0 ||
                    casterState[Layout.PlayerReloading] != 0 ||
                    net.Tick < Layout.U32(casterState, Layout.PlayerNextFire)) return;
                int stats = Layout.RaidRules + Layout.RuleWeaponStats + spell * Layout.WeaponStatsSize;
                range = SpellRange(spell);
                float bestAngle = AimAssistCos;
                foreach (var pair in remotes)
                {
                    if (!pair.Value.Active) continue;
                    var delta = pair.Value.Position - local.Position;
                    float dot = Vector3.Dot(direction, delta.normalized);
                    if (delta.sqrMagnitude > range * range || dot <= bestAngle ||
                        !map.ClearLine(Round(new Vector2(local.Position.x, -local.Position.z) * 100),
                            Round(new Vector2(pair.Value.Position.x, -pair.Value.Position.z) * 100))) continue;
                    targetKey = pair.Key;
                    bestAngle = dot;
                }
                if (targetKey != null) direction = (remotes[targetKey].Position - local.Position).normalized;
                if (!net.TryCast(targetKey == null ? null : new PublicKey(targetKey),
                    Round(new Vector2(direction.x, -direction.z) * 100))) return;
                nextCast = now + raidState[stats + 2] * tickMs / 1000;
            }
            else nextCast = now + PracticeCooldowns[spell];

            Vector3 end = targetKey == null ? TraceEnd(origin, direction, range)
                : remotes[targetKey].Position + Vector3.up * 1.18f;
            local.Cast((SpellKind)spell);
            spellEffects.Cast((SpellKind)spell, origin, end, now, true);
            feel.OnLocalCast((SpellKind)spell);
        }

        float SpellRange(int spell) =>
            Layout.U16(raidState, Layout.RaidRules + Layout.RuleWeaponStats + spell * Layout.WeaponStatsSize + 3) * .01f;

        static Vector3 CastOrigin(Vector3 position, Quaternion aim) =>
            position + Vector3.up * 1.42f + aim * new Vector3(-.3f, 0, .62f); // wand tip, left hand (cast animation)

        static Vector3 TraceEnd(Vector3 origin, Vector3 direction, float range) =>
            Physics.Raycast(origin, direction, out var hit, range) ? hit.point : origin + direction * range;

        static Vector2Int Round(Vector2 value) => new(Mathf.RoundToInt(value.x), Mathf.RoundToInt(value.y));

        void PlaceLocal(Vector2Int point, bool teleport)
        {
            Vector3 world = WarehouseMap.World(point) + correction;
            bool lobby = !Playing;
            if (teleport)
            {
                if (lobbyPortraitLight != null)
                {
                    lobbyPortraitLight.enabled = lobby;
                    if (lobby) lobbyPortraitLight.transform.position = world + new Vector3(-1.3f, 2.05f, .46f);
                }
                var shoulder = rig.GetComponent<CinemachineThirdPersonFollow>();
                shoulder.CameraDistance = lobby ? 2.62f : 3.35f;
                shoulder.CameraSide = lobby ? 0 : 1;
                shoulder.ShoulderOffset = new Vector3(lobby ? .78f : .56f, .24f, 0);
                rig.PreviousStateIsValid = false;
            }
            local.Pose(world, Quaternion.Euler(0, lobby ? yaw + 165 : yaw, 0), teleport);
            pivot.SetPositionAndRotation(world + Vector3.up * (lobby ? 1.08f : 1.4f),
                Quaternion.Euler(lobby ? 3 : pitch, yaw, 0));
        }

        void ReadControls(out Vector2 move, out Vector2 look, out bool sprint)
        {
            move = Vector2.zero;
            look = Vector2.zero;
            sprint = false;
            var keys = Keyboard.current;
            if (keys != null)
            {
                move = new Vector2((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                    (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0));
                move = Vector2.ClampMagnitude(move, 1);
                sprint = keys.shiftKey.isPressed;
            }
            if (Mouse.current != null && Cursor.lockState == CursorLockMode.Locked)
                look = Mouse.current.delta.ReadValue() * .13f;
            if (Gamepad.current is { } pad)
            {
                var stick = pad.leftStick.ReadValue();
                if (stick.sqrMagnitude > move.sqrMagnitude)
                {
                    move = stick;
                    sprint = stick.sqrMagnitude > .64f;
                }
                look += pad.rightStick.ReadValue() * (155 * Time.unscaledDeltaTime);
            }

            bool movingTouch = false, aimingTouch = false;
            foreach (var touch in Touch.activeTouches)
            {
                if (touch.phase is UnityEngine.InputSystem.TouchPhase.Ended or UnityEngine.InputSystem.TouchPhase.Canceled)
                    continue;
                if (touch.began && touch.screenPosition.y < Screen.height * .84f)
                {
                    if (moveFinger < 0 && touch.screenPosition.x < Screen.width * .48f)
                    {
                        moveFinger = touch.touchId;
                        touchOrigin = touch.screenPosition;
                    }
                    else if (aimFinger < 0 && touch.screenPosition.x >= Screen.width * .48f) aimFinger = touch.touchId;
                }
                if (touch.touchId == moveFinger)
                {
                    movingTouch = true;
                    move = Vector2.ClampMagnitude((touch.screenPosition - touchOrigin) / (Screen.height * .095f), 1);
                    sprint = move.sqrMagnitude > .64f;
                }
                if (touch.touchId == aimFinger)
                {
                    aimingTouch = true;
                    look += touch.delta * (125f / Screen.height);
                }
            }
            if (!movingTouch) moveFinger = -1;
            if (!aimingTouch) aimFinger = -1;
            touchMovement = movingTouch;
            Stick = movingTouch ? move : Vector2.zero;
        }

        void LockCursor()
        {
            if (!Application.isMobilePlatform) Cursor.lockState = CursorLockMode.Locked;
        }

        void OnDisable() => EnhancedTouchSupport.Disable();
        void OnDestroy()
        {
            Application.deepLinkActivated -= ReadLaunchLink;
            net?.Dispose();
            spellEffects?.Release();
            hazardEffects?.Dispose();
            overlay?.Release();
        }
    }
}
