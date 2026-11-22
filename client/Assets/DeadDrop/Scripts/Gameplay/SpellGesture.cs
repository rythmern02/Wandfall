using System.Collections.Generic;
using UnityEngine;

namespace DeadDrop.Gameplay
{
    // Additive wand choreography over the rig's movement clips. The movement root stays authoritative.
    sealed class SpellGesture : MonoBehaviour
    {
        readonly Dictionary<string, Transform> bones = new();
        Transform chest, upper, lower, wrist, offArm, offElbow;
        readonly Quaternion[] unposed = new Quaternion[6];
        Transform[] posed;
        double start;
        float duration;
        SpellKind spell;
        bool applied;

        public void Bind()
        {
            foreach (var joint in GetComponentsInChildren<Transform>(true))
                bones.TryAdd(joint.name, joint);
            chest = bones["Chest"];
            upper = bones["UpperArm.R"];
            lower = bones["LowerArm.R"];
            wrist = bones["Wrist.R"];
            offArm = bones["UpperArm.L"];
            offElbow = bones["LowerArm.L"];
            posed = new[] { chest, upper, lower, wrist, offArm, offElbow };
            bones.Clear();
        }

        public void Cast(SpellKind kind)
        {
            spell = kind;
            start = Time.realtimeSinceStartupAsDouble;
            duration = kind switch
            {
                SpellKind.Spark => .33f,
                SpellKind.Scatter => .49f,
                SpellKind.Beam => .52f,
                _ => .77f
            };
        }

        void Update() => Restore();
        void OnDisable() => Restore();

        void Restore()
        {
            if (!applied) return;
            for (int i = 0; i < posed.Length; i++) posed[i].localRotation = unposed[i];
            applied = false;
        }

        void LateUpdate()
        {
            float phase = (float)(Time.realtimeSinceStartupAsDouble - start) / duration;
            if (posed == null || duration <= 0 || phase >= 1) return;
            for (int i = 0; i < posed.Length; i++) unposed[i] = posed[i].localRotation;
            applied = true;
            float weight = Mathf.SmoothStep(0, 1, Mathf.Min(phase * 9, (1 - phase) * 3));
            float arc = Mathf.SmoothStep(-1, 1, phase * 1.6f);
            float recoil = Mathf.Sin(phase * Mathf.PI * 2) * Mathf.Exp(-phase * 2);
            Vector3 shoulderAim, forearmAim;
            float twist, flick;
            switch (spell)
            {
                case SpellKind.Spark:
                    shoulderAim = new Vector3(.2f, -.13f + recoil * .18f, 1);
                    forearmAim = new Vector3(-.18f, .22f - recoil * .39f, 1);
                    twist = -12;
                    flick = -35 * recoil;
                    break;
                case SpellKind.Scatter:
                    shoulderAim = new Vector3(.42f + arc * .48f, -.10f, .77f);
                    forearmAim = new Vector3(arc * 1.13f, .03f + recoil * .28f, 1);
                    twist = arc * 29;
                    flick = arc * 50;
                    break;
                case SpellKind.Beam:
                    shoulderAim = new Vector3(.17f, .11f, 1);
                    forearmAim = new Vector3(-.15f, .09f + recoil * .18f, 1);
                    twist = -19;
                    flick = 9 * recoil;
                    break;
                default:
                    shoulderAim = new Vector3(.32f - arc * .37f, .68f, .58f);
                    forearmAim = new Vector3(-.32f + arc * .36f, .92f, .39f);
                    twist = -arc * 14;
                    flick = arc * 70;
                    break;
            }
            chest.rotation = Quaternion.AngleAxis(twist * weight, transform.up) * chest.rotation;
            Aim(upper, lower, shoulderAim, weight);
            Aim(lower, wrist, forearmAim, weight);
            wrist.rotation = Quaternion.AngleAxis(flick * weight, transform.forward) * wrist.rotation;
            if (spell is SpellKind.Beam or SpellKind.Ward)
                Aim(offArm, offElbow, new Vector3(-.13f, .23f, .69f), weight * .8f);
        }

        void Aim(Transform bone, Transform next, Vector3 direction, float weight)
        {
            var delta = Quaternion.FromToRotation(next.position - bone.position, transform.TransformDirection(direction));
            bone.rotation = Quaternion.Slerp(bone.rotation, delta * bone.rotation, weight);
        }
    }
}
