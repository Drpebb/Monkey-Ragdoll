// Stops the game from turning you while the stick works the menu.
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace MonkeyRagdoll
{
    /// <summary>The game's own switch for this: things that need the stick (the arcade machines, RC toys) put themselves on a list, and while that list is not empty the stick does not turn you.</summary>
    internal sealed class TurnHold : ISnapTurnOverride
    {
        private GorillaSnapTurn _turn;
        private int _asked = -1000;

        public bool On { get; private set; }

        public void Set(bool hold)
        {
            if (!hold)
            {
                if (On && _turn != null) _turn.UnsetTurningOverride(this);
                On = false;
                return;
            }
            _asked = Time.frameCount;
            if (_turn == null) { GorillaTagger t = GorillaTagger.Instance; _turn = t != null ? t.GetComponent<GorillaSnapTurn>() : null; }
            if (_turn == null) return;
            _turn.SetTurningOverride(this);             // does nothing when it is on the list already
            On = true;
        }

        // The game asks this every frame and strikes out whoever says no. Set(false) always comes first; this is only for a menu that broke.
        public bool TurnOverrideActive() { return Time.frameCount - _asked < 90; }
    }
}
