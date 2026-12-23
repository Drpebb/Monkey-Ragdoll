// The two handles of the menu: the bar under it moves it, the arc at its bottom right corner sizes it.
using System;
using UnityEngine;

namespace MonkeyRagdoll
{
    /// <summary>Parts of the world, not of the page, so they work while the page is busy and cost no redraw. They grow and shrink with the menu.</summary>
    internal sealed class WindowFrame
    {
        public enum Part { None, Bar, Corner }
        public enum Look { Hidden, Idle, Lit, Held }

        // In 1920ths of the menu's width.
        private const float BarWide = 300f, BarThick = 16f, BarDrop = 46f;      // the bar: across, thick, how far its middle hangs under the menu
        private const float PageRound = 28f, ArcGap = 26f, ArcThick = 14f;      // the page's own corner, the gap to the arc, the arc's thickness
        private const float NearReach = 0.065f;                                 // a hand this close (metres) can take hold

        private readonly Surface _panel;
        private readonly Transform _root;
        private readonly Action<string> _say;
        private GameObject _bar, _corner;
        private Material _barMat, _cornerMat;
        private Mesh _barMesh, _cornerMesh;
        private bool _failed;

        public WindowFrame(Surface panel, Transform root, Action<string> say) { _panel = panel; _root = root; _say = say; }

        private float Px { get { return _panel.WidthM / 1920f; } }
        public Look BarLook { get; private set; }
        public Look CornerLook { get; private set; }

        /// <summary>The middle of the bar and of the corner arc, on the menu's own flat (metres from its middle).</summary>
        public Vector2 BarAt { get { return new Vector2(0f, -_panel.HeightM * 0.5f - BarDrop * Px); } }
        public Vector2 CornerAt
        {
            get
            {
                float along = (PageRound + ArcGap) * Px * 0.7071f - PageRound * Px;
                return new Vector2(_panel.WidthM * 0.5f + along, -_panel.HeightM * 0.5f - along);
            }
        }

        /// <summary>Which handle a beam that meets the menu's flat at this point is on. The zones are far bigger than what is drawn.</summary>
        public Part At(Vector2 p, bool corner)
        {
            float px = Px;
            if (corner && (p - CornerAt).magnitude < 58f * px && (p.x > _panel.WidthM * 0.5f || p.y < -_panel.HeightM * 0.5f)) return Part.Corner;
            Vector2 b = BarAt;
            if (Mathf.Abs(p.x - b.x) < (BarWide * 0.5f + 50f) * px && p.y < -_panel.HeightM * 0.5f - 6f * px && p.y > b.y - 48f * px) return Part.Bar;
            return Part.None;
        }

        /// <summary>Which handle this hand is at (its middle or its fingertip, in the world).</summary>
        public Part Near(Vector3 hand, Vector3 finger, bool corner, float reach = NearReach)
        {
            Vector3 a = _panel.Transform.InverseTransformPoint(hand), b = _panel.Transform.InverseTransformPoint(finger);
            float half = (BarWide - BarThick) * 0.5f * Px;
            Vector2 bar = BarAt, arc = CornerAt;
            float toBar = Mathf.Min(ToBar(a, bar, half), ToBar(b, bar, half));
            float toArc = corner ? Mathf.Min(Vector3.Distance(a, arc), Vector3.Distance(b, arc)) : float.MaxValue;
            if (toBar > reach && toArc > reach) return Part.None;
            return toArc < toBar ? Part.Corner : Part.Bar;
        }
        private static float ToBar(Vector3 p, Vector2 bar, float half) { return Vector3.Distance(p, new Vector3(Mathf.Clamp(p.x, bar.x - half, bar.x + half), bar.y, 0f)); }

        public void Draw(Look bar, Look corner)
        {
            if (bar == Look.Hidden && corner == Look.Hidden) { Hide(); return; }
            if (!Make()) return;
            float px = Px;
            BarLook = Place(_bar, _barMat, bar, BarLook, BarAt, px);
            // The arc's mesh is drawn around the middle of the page's own rounded corner.
            CornerLook = Place(_corner, _cornerMat, corner, CornerLook, new Vector2(_panel.WidthM * 0.5f - PageRound * px, -_panel.HeightM * 0.5f + PageRound * px), px);
        }

        private Look Place(GameObject g, Material m, Look look, Look was, Vector2 at, float px)
        {
            bool on = look != Look.Hidden;
            if (g.activeSelf != on) g.SetActive(on);
            if (on)
            {
                Transform t = _panel.Transform;
                g.transform.SetPositionAndRotation(t.TransformPoint(at), t.rotation);
                g.transform.localScale = Vector3.one * px;
                if (look != was) m.SetColor(_panel.ColourProperty, _panel.White(look == Look.Held ? 1f : look == Look.Lit ? 0.8f : 0.34f));
            }
            return look;
        }

        public void Hide()
        {
            if (_bar != null && _bar.activeSelf) _bar.SetActive(false);
            if (_corner != null && _corner.activeSelf) _corner.SetActive(false);
            BarLook = CornerLook = Look.Hidden;
        }

        private bool Make()
        {
            if (_bar != null) return true;
            if (_failed) return false;
            try
            {
                _barMesh = Shapes.Stroke("MonkeyRagdoll.Bar", BarWide, BarThick);
                _cornerMesh = Shapes.Arc("MonkeyRagdoll.Corner", PageRound + ArcGap, ArcThick, -82f, -8f);
                _barMat = _panel.OverlayMaterial(); _cornerMat = _panel.OverlayMaterial();
                _barMat.name = "MonkeyRagdoll.Bar"; _cornerMat.name = "MonkeyRagdoll.Corner";
                _barMat.SetTexture(_panel.TextureProperty, Texture2D.whiteTexture); _cornerMat.SetTexture(_panel.TextureProperty, Texture2D.whiteTexture);
                int layer = _panel.Transform.gameObject.layer;
                _bar = Shapes.Thing("MonkeyRagdoll.Bar", _barMesh, _barMat, _root, layer);
                _corner = Shapes.Thing("MonkeyRagdoll.Corner", _cornerMesh, _cornerMat, _root, layer);
                return true;
            }
            catch (Exception ex)
            {
                _failed = true;
                _say("The menu's handles could not be drawn (" + ex.Message + ").");
                Destroy();
                return false;
            }
        }

        public void Destroy()
        {
            Shapes.Drop(_bar); Shapes.Drop(_corner); Shapes.Drop(_barMat); Shapes.Drop(_cornerMat); Shapes.Drop(_barMesh); Shapes.Drop(_cornerMesh);
            _bar = _corner = null;
            BarLook = CornerLook = Look.Hidden;
        }
    }
}
