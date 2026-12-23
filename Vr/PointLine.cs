// Where a hand points: the line of its index finger as if held straight.
using System;
using UnityEngine;

namespace MonkeyRagdoll
{
    /// <summary>
    /// The game curls the finger as you pull the trigger (and a little when you only rest on it), so a beam along the finger as it is drawn
    /// would swing down on every click. Worked out from the monkey's finger joints, which are the same whatever the monkey is doing.
    /// </summary>
    internal static class PointLine
    {
        /// <summary>The straight finger's tip (metres, at the monkey's present size) and direction, in the turn of the hand's target.</summary>
        public static bool Read(VRRig rig, bool left, out Vector3 tip, out Vector3 along, out string why)
        {
            tip = Vector3.zero; along = Vector3.forward; why = "";
            VRMapIndex map = left ? rig.leftIndex : rig.rightIndex;
            if (map == null || map.fingerBone1 == null || map.fingerBone2 == null || map.fingerBone3 == null) { why = "no finger joints"; return false; }
            Transform a = map.fingerBone1, b = map.fingerBone2, c = map.fingerBone3;
            // The joints must hang in one chain under the hand, or the sum below means nothing.
            Transform palm = a.parent;
            while (palm != null && !palm.name.StartsWith("hand", StringComparison.OrdinalIgnoreCase)) palm = palm.parent;
            if (palm == null || b.parent != a || c.parent != b) { why = "the finger joints hang differently"; return false; }
            Vector3 end = c.childCount > 0 ? c.GetChild(0).localPosition : c.localPosition;
            float bone = c.localPosition.magnitude;
            if (end.magnitude < bone * 0.2f || end.magnitude > bone * 3f) end = c.localPosition;

            Matrix4x4 m = palm.worldToLocalMatrix * a.parent.localToWorldMatrix;
            Vector3 knuckle = m.MultiplyPoint3x4(a.localPosition);
            m *= Matrix4x4.TRS(a.localPosition, Quaternion.Euler(map.startingAngle1), a.localScale);
            m *= Matrix4x4.TRS(b.localPosition, Quaternion.Euler(map.startingAngle2), b.localScale);
            m *= Matrix4x4.TRS(c.localPosition, Quaternion.Euler(map.startingAngle3), c.localScale);
            Vector3 at = m.MultiplyPoint3x4(end), line = at - knuckle;
            if (!(line.sqrMagnitude > 1e-8f)) { why = "the finger has no length"; return false; }
            tip = at * palm.lossyScale.x; along = line.normalized;
            return true;
        }
    }
}
