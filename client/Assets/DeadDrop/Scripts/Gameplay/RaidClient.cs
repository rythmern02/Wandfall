using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DeadDrop.Chain;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace DeadDrop.Gameplay
{
    public sealed class RaidClient : MonoBehaviour
    {
        [SerializeField] WarehouseMap map;
        [SerializeField] Transform pivot;
        [SerializeField] CinemachineCamera rig;

        readonly Dictionary<string, Actor> remotes = new();
        readonly List<InputFrame> pending = new();
        RaidNet net;
        RaidOverlay overlay;
        Actor local;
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

            readonly Transform root, left, right;
            readonly List<Sample> samples = new();
            float stride, phase;
            public Actor(WarehouseMap map, Transform parent, bool local)
            {
                root = map.AddOperator(parent, local, out left, out right);
            }

            public void Show(bool show)
            {
                if (!show) samples.Clear();
                root.gameObject.SetActive(show);
            }

            public void Pose(Vector3 point, Quaternion rotation, bool teleport = false)
            {
                float dt = Time.unscaledDeltaTime;
                float speed = teleport || dt <= 0 ? 0 : Vector3.Distance(point, root.position) / dt;
                root.SetPositionAndRotation(point, rotation);
                stride = Mathf.Lerp(stride, Mathf.Clamp(speed * 6, 0, 31), 1 - Mathf.Exp(-dt * 14));
                phase += dt * Mathf.Lerp(7, 15, Mathf.Clamp01(speed / 6));
                float angle = Mathf.Sin(phase) * stride;
                left.localRotation = Quaternion.Euler(angle, 0, 0);
                right.localRotation = Quaternion.Euler(-angle, 0, 0);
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
            }
        }

        public void Configure(WarehouseMap warehouse, Transform shoulderPivot, CinemachineCamera cameraRig)
        {
            map = warehouse;
            pivot = shoulderPivot;
            rig = cameraRig;
        }

        void OnEnable() => EnhancedTouchSupport.Enable();

        void Start()
        {
            Application.targetFrameRate = 60;
            overlay = new RaidOverlay(transform, JoinRaid, StartPreview);
            local = new Actor(map, transform, true);
            position = map.PreviewSpawn;
            PlaceLocal(position, true);
        }

        void StartPreview()
        {
            if (waiting || live) return;
            preview = true;
            alive = true;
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
            overlay.SetStatus("WAREHOUSE  /  PRACTICE");
            LockCursor();
        }

        void JoinRaid()
        {
            if (waiting || live) return;
            waiting = true;
            overlay.SetBusy(true);
            net?.Dispose();
            net = new RaidNet();
            net.Status += overlay.SetStatus;
            net.RaidChanged += OnRaid;
            net.PlayerChanged += OnPlayer;
            JoinAsync().Forget();
        }

        async UniTaskVoid JoinAsync()
        {
            try { await net.Join(); }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (!this) return;
                overlay.SetStatus(e.Message);
                overlay.SetBusy(false);
                waiting = false;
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
                overlay.SetBusy(true);
                overlay.SetStatus("RAID COMPLETE");
                Cursor.lockState = CursorLockMode.None;
                return;
            }
            map.SetRaidObjects(state);
            if (!live)
            {
                tickMs = Layout.U16(state, Layout.RaidRules + Layout.RuleTickMs);
                walkPerTick = (int)(Layout.U16(state, Layout.RaidRules + Layout.RuleWalkSpeed) * tickMs / 1000);
                sprintPerTick = (int)(Layout.U16(state, Layout.RaidRules + Layout.RuleSprintSpeed) * tickMs / 1000);
                live = true;
                lastTick = Time.realtimeSinceStartupAsDouble;
                overlay.SetPlaying(true);
                LockCursor();
            }
        }

        void OnPlayer(string key, byte[] state)
        {
            bool active = state[Layout.PlayerStatus] == 0;
            var point = new Vector2Int(Layout.I32(state, Layout.PlayerX), Layout.I32(state, Layout.PlayerY));
            if (key == net.LocalPlayer.Key)
            {
                var counter = Layout.U64(state, Layout.PlayerLastCounter);
                if (counter < acknowledged) return;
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
                if (!active) overlay.SetStatus("OPERATOR DOWN");
                Reconcile();
            }
            else
            {
                if (!remotes.TryGetValue(key, out var actor))
                    remotes.Add(key, actor = new Actor(map, transform, false));
                actor.Show(active);
                if (!active) return;
                var aim = new Vector3(BitConverter.ToInt16(state, Layout.PlayerAimX), 0,
                    -BitConverter.ToInt16(state, Layout.PlayerAimY));
                var rotation = aim.sqrMagnitude > 0 ? Quaternion.LookRotation(aim) : Quaternion.identity;
                actor.Push(WarehouseMap.World(point), rotation, Time.realtimeSinceStartupAsDouble);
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
            if (!Playing) return;

            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                Cursor.lockState = CursorLockMode.None;
                if (preview)
                {
                    preview = false;
                    overlay.SetPlaying(false);
                    overlay.SetStatus("FREE PLAY  /  DEVNET");
                    return;
                }
            }
            if (!Application.isMobilePlatform && Mouse.current?.leftButton.wasPressedThisFrame == true) LockCursor();

            ReadControls(out var move, out var look, out bool sprint);
            yaw = Mathf.Repeat(yaw + look.x, 360);
            pitch = Mathf.Clamp(pitch - look.y, -20, 53);
            bool ready = alive && (preview || net.Connected);
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            double now = Time.realtimeSinceStartupAsDouble;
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
                if (pending.RemoveAll(frame => now - frame.SentAt > 1) > 0) Reconcile();
                foreach (var remote in remotes.Values) remote.Interpolate(now);
                if (alive) overlay.SetStatus(ready ? "PRIVATE ROLLUP  /  LIVE" : "PRIVATE ROLLUP  /  RECONNECTING");
            }
            correction *= Mathf.Exp(-dt * 14);
            PlaceLocal(map.Slide(position, Round(partial)), false);
            overlay.SetStick(touchMovement, Stick);
        }

        static Vector2Int Round(Vector2 value) => new(Mathf.RoundToInt(value.x), Mathf.RoundToInt(value.y));

        void PlaceLocal(Vector2Int point, bool teleport)
        {
            Vector3 world = WarehouseMap.World(point) + correction;
            if (teleport) rig.PreviousStateIsValid = false;
            local.Pose(world, Quaternion.Euler(0, yaw, 0), teleport);
            pivot.SetPositionAndRotation(world + Vector3.up * 1.4f, Quaternion.Euler(pitch, yaw, 0));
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
        void OnDestroy() => net?.Dispose();
    }
}
