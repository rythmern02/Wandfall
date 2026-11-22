using UnityEngine;

namespace DeadDrop.Gameplay
{
    // Plays the rig's real casting animation on an upper-body layer (Veil Scholar animator: "Cast"
    // trigger, "CastSpeed"), so casting works while walking or sprinting.
    sealed class SpellGesture : MonoBehaviour
    {
        static readonly int CastTrigger = Animator.StringToHash("Cast");
        static readonly int CastSpeed = Animator.StringToHash("CastSpeed");
        Animator animator;
        public double LastCast { get; private set; } = double.NegativeInfinity;

        public void Bind() => animator = GetComponent<Animator>();

        public void Cast(SpellKind kind)
        {
            LastCast = Time.realtimeSinceStartupAsDouble;
            if (animator == null) return;
            // Torpora is a snap cast; Mortis Verbum and the guardian are slower, heavier gestures.
            animator.SetFloat(CastSpeed, kind switch
            {
                SpellKind.Spark => 1.6f,
                SpellKind.Scatter => 1.15f,
                SpellKind.Beam => 1.3f,
                _ => .9f,
            });
            animator.SetTrigger(CastTrigger);
        }
    }
}
