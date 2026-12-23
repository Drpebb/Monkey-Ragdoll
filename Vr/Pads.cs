// The controllers as the menu reads them.
using UnityEngine;

namespace MonkeyRagdoll
{
    /// <summary>One controller's trigger, grip and stick, with "just pulled" kept for one frame.</summary>
    internal sealed class Pad
    {
        // Pulled past the first number counts as held, eased back past the second as let go, so a finger resting half way never flickers.
        private const float TriggerOn = 0.55f, TriggerOff = 0.35f, GripOn = 0.6f, GripOff = 0.4f;

        public float Trigger;
        public Vector2 Stick;
        public bool TriggerHeld, GripHeld, TriggerDown, GripDown;

        public void Feed(float trigger, float grip, Vector2 stick)
        {
            Trigger = trigger; Stick = stick;
            bool t = trigger > (TriggerHeld ? TriggerOff : TriggerOn), g = grip > (GripHeld ? GripOff : GripOn);
            TriggerDown = t && !TriggerHeld; GripDown = g && !GripHeld;
            TriggerHeld = t; GripHeld = g;
        }

        /// <summary>The menu opens: whatever is squeezed now was squeezed before and is not a press on it.</summary>
        public void Forget() { Trigger = 1f; Stick = Vector2.zero; TriggerHeld = GripHeld = true; TriggerDown = GripDown = false; }
    }

    internal static class Pads
    {
        public static readonly Pad Left = new Pad(), Right = new Pad();
        /// <summary>Self-test: the test feeds them.</summary>
        internal static bool Testing;

        public static void Forget() { Left.Forget(); Right.Forget(); }

        public static void Read()
        {
            if (Testing) return;
            ControllerInputPoller p = ControllerInputPoller.instance;
            if (p == null) { Left.Feed(0f, 0f, Vector2.zero); Right.Feed(0f, 0f, Vector2.zero); return; }
            Left.Feed(p.leftControllerIndexFloat, p.leftControllerGripFloat, p.leftControllerPrimary2DAxis);
            Right.Feed(p.rightControllerIndexFloat, p.rightControllerGripFloat, p.rightControllerPrimary2DAxis);
        }
    }
}
