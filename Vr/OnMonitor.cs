// Draws the menu straight onto the game window, after the game, on whole pixels: nothing in the world can cover it and no letter is softened.
using UnityEngine;

namespace MonkeyRagdoll
{
    internal sealed class OnMonitor : MonoBehaviour
    {
        internal Surface What;
        internal Rect Where { get; private set; }
        /// <summary>Screen pixels for each pixel of the page.</summary>
        internal float Each { get; private set; }

        private int _pageW, _pageH;
        private Material _exact;
        private bool _looked;

        public static OnMonitor Make(Surface what, int pageW, int pageH)
        {
            OnMonitor m = Shapes.Empty("MonkeyRagdoll.Monitor", null).AddComponent<OnMonitor>();
            m.What = what; m._pageW = pageW; m._pageH = pageH;
            m.useGUILayout = false;
            m.enabled = false;
            return m;
        }

        /// <summary>Fits it to the window as it is now.</summary>
        public void Fit()
        {
            Where = PanelMath.OnWindow(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height), _pageW, _pageH, out float each);
            Each = each;
            What.SetExact(each >= 1f);
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint || What == null || What.Picture == null) return;
            if (!_looked)
            {
                _looked = true;
                Shader s = Shader.Find("Legacy Shaders/Particles/Alpha Blended Premultiply");
                if (s == null) s = Shader.Find("Particles/Alpha Blended Premultiply");
                if (s != null && What.Premultiplied) _exact = new Material(s) { name = "MonkeyRagdoll.Monitor", hideFlags = HideFlags.HideAndDontSave };
            }
            GUI.depth = 900;                            // under the windows of other tools
            // The plain way multiplies see-through pixels by their alpha once more: only when the game lacks the right shader.
            if (_exact == null) { GUI.DrawTexture(Where, What.Picture, ScaleMode.StretchToFill, true); return; }
            bool was = GL.sRGBWrite;
            GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Graphics.DrawTexture(Where, What.Picture, new Rect(0f, 0f, 1f, 1f), 0, 0, 0, 0, Color.white, _exact);
            GL.sRGBWrite = was;
        }

        private void OnDestroy() { Shapes.Drop(_exact); }
    }
}
