// The beam from your index finger to the menu.
using System;
using UnityEngine;

namespace MonkeyRagdoll
{
    /// <summary>Only shows while it points at the menu. The aim is calmed (PanelMath.Calm).</summary>
    internal sealed class Laser
    {
        private const float Wide = 0.0022f;       // the beam at the menu, across
        private const float DotSize = 0.007f;

        private readonly Surface _panel;
        private readonly Transform _root;
        private readonly Action<string> _say;
        private GameObject _go, _dot;
        private LineRenderer _line;
        private Texture2D _fade;
        private Mesh _ball;
        private Material _mat, _dotMat;
        private bool _failed;

        /// <summary>The hand that points: the right one, or the last one whose trigger was pulled at a floating menu.</summary>
        public bool Left;
        public Vector3 From { get; private set; }
        public Vector3 Dir { get; private set; }
        public bool Shown { get { return _go != null && _go.activeSelf; } }

        private Vector3 _calm;                    // in the player's own space: turning with the stick is not hand movement
        private bool _known, _knownLeft;
        private int _aimFrame = -1;

        public Laser(Surface panel, Transform root, Action<string> say) { _panel = panel; _root = root; _say = say; }

        /// <summary>The next aim starts where the hand points, with nothing carried over.</summary>
        public void Forget() { _known = false; }

        public void Aim(Vector3 from, Vector3 dir, Transform frame, float dt)
        {
            From = from;
            Vector3 want = frame != null ? frame.InverseTransformDirection(dir) : dir;
            if (!_known || _knownLeft != Left) { _calm = want; _known = true; _knownLeft = Left; }
            else if (_aimFrame != Time.frameCount) _calm = PanelMath.Calm(_calm, want, dt);
            _aimFrame = Time.frameCount;
            Dir = (frame != null ? frame.TransformDirection(_calm) : _calm).normalized;
        }

        /// <summary>Where a ray meets the menu: u,v from the left and the top (outside 0..1 = beside it) and how far along the ray.</summary>
        public static bool Hit(Surface panel, Vector3 from, Vector3 dir, out float u, out float v, out float away)
        {
            u = v = 0f;
            Transform t = panel.Transform;
            if (!PanelMath.Meets(from, dir, t.position, t.forward, out away)) return false;
            panel.WorldToPage(from + dir * away, out u, out v, out _);
            return true;
        }

        /// <summary>The beam up to this point, with its dot there (pressed: a little smaller).</summary>
        public void Draw(Vector3 to, bool pressed)
        {
            if (!Make()) return;
            float far = Mathf.Max(1f, Vector3.Distance(From, to) / 0.6f);
            _line.SetPosition(0, _root.InverseTransformPoint(From));
            _line.SetPosition(1, _root.InverseTransformPoint(to));
            _line.startWidth = Wide * 0.6f; _line.endWidth = Wide * far;
            _dot.transform.position = to;
            _dot.transform.localScale = Vector3.one * (DotSize * far * (pressed ? 0.7f : 1f));
            if (!_go.activeSelf) _go.SetActive(true);
            if (!_dot.activeSelf) _dot.SetActive(true);
        }

        public void Hide()
        {
            if (_go != null && _go.activeSelf) _go.SetActive(false);
            if (_dot != null && _dot.activeSelf) _dot.SetActive(false);
        }

        private bool Make()
        {
            if (_go != null) return true;
            if (_failed) return false;
            try
            {
                // See-through at the finger, solid at the menu, so it never hides your own hand.
                _fade = new Texture2D(32, 1, TextureFormat.RGBA32, false, false) { name = "MonkeyRagdoll.Beam", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                for (int i = 0; i < 32; i++) _fade.SetPixel(i, 0, _panel.White(Mathf.Lerp(0.04f, 0.85f, Mathf.SmoothStep(0f, 1f, i / 31f))));
                _fade.Apply(false, true);
                _go = Shapes.Empty("MonkeyRagdoll.Beam", _root);
                _go.layer = _panel.Transform.gameObject.layer;
                _line = _go.AddComponent<LineRenderer>();
                _line.useWorldSpace = false;
                _line.positionCount = 2;
                _line.alignment = LineAlignment.View;
                _line.textureMode = LineTextureMode.Stretch;
                _mat = _panel.OverlayMaterial();
                _mat.name = "MonkeyRagdoll.Beam";
                _mat.SetTexture(_panel.TextureProperty, _fade);
                Shapes.Dress(_line, _mat);

                _dotMat = _panel.OverlayMaterial();
                _dotMat.name = "MonkeyRagdoll.BeamDot";
                _dotMat.SetTexture(_panel.TextureProperty, Texture2D.whiteTexture);
                _ball = Shapes.Ball("MonkeyRagdoll.Ball");
                _dot = Shapes.Thing("MonkeyRagdoll.BeamDot", _ball, _dotMat, _root, _go.layer);
                return true;
            }
            catch (Exception ex)
            {
                _failed = true;
                _say("The laser could not be drawn (" + ex.Message + ").");
                Destroy();
                return false;
            }
        }

        public void Destroy()
        {
            Shapes.Drop(_go); Shapes.Drop(_dot); Shapes.Drop(_mat); Shapes.Drop(_dotMat); Shapes.Drop(_fade); Shapes.Drop(_ball);
            _go = _dot = null; _line = null;
        }
    }
}
