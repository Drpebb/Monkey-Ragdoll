// One flat picture in the world (the menu, the emote wheel).
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace MonkeyRagdoll
{
    /// <summary>
    /// Seen from its -Z side: +X is the viewer's right, +Y is up. Give it pixels with Upload: BGRA, colour multiplied by alpha as it is
    /// written, bottom row first. What see-through pixels need for the game's linear light is done here, not by the page.
    /// </summary>
    internal sealed class Surface
    {
        private readonly int _w, _h;
        private readonly string _name;
        private readonly Action<string> _say;
        private readonly Dictionary<int, Texture2D> _bands = new Dictionary<int, Texture2D>();     // small pictures for sending only the changed rows, by height
        private readonly Vector3[] _corners = new Vector3[4];
        private GameObject _go;
        private Mesh _mesh;
        private Material _material;
        private Texture2D _texture;
        private RenderTexture _mipped;
        private bool _whole = true, _bandsFailed, _exact;               // _whole: the next picture must be sent in full

        private static byte[] _table;                                   // see PanelMath.BlendTable
        private static bool _tableMade, _tableFor;

        public Transform Transform { get { return _go != null ? _go.transform : null; } }
        public float WidthM { get; private set; } = 0.3f;
        public float HeightM { get; private set; }
        public string TextureProperty { get; private set; } = "_BaseMap";
        public bool Premultiplied { get; private set; }
        public bool Created { get { return _go != null; } }
        public bool Shown { get { return _go != null && _go.activeSelf; } }
        /// <summary>The picture it is drawn with.</summary>
        public Texture Picture { get { return _mipped != null ? (Texture)_mipped : _texture; } }

        public Surface(int width, int height, string name, Action<string> say)
        {
            _w = width; _h = height; _name = "MonkeyRagdoll." + name; _say = say ?? (s => { });
            HeightM = WidthM * _h / _w;
        }

        public bool Create()
        {
            if (_go != null) return true;
            try
            {
                Shader shader = Pick(out bool premultiplied);
                if (shader == null) { _say("The game has nothing to draw the menu with."); return false; }
                Premultiplied = premultiplied;
                TextureProperty = premultiplied ? "_BaseMap" : "_MainTex";
                if (!_tableMade || _tableFor != premultiplied)
                {
                    _table = PanelMath.BlendTable(premultiplied, QualitySettings.activeColorSpace == ColorSpace.Linear);
                    _tableMade = true; _tableFor = premultiplied;
                }

                _texture = new Texture2D(_w, _h, TextureFormat.BGRA32, false, false) { name = _name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                MakeMips();

                _material = new Material(shader) { name = _name, hideFlags = HideFlags.HideAndDontSave };
                if (premultiplied)
                {
                    // The game's plain unlit shader, set up as a see-through surface that takes colours already multiplied by alpha.
                    _material.SetFloat("_Surface", 1f);
                    _material.SetFloat("_Blend", 1f);
                    _material.SetFloat("_SrcBlend", (float)BlendMode.One);
                    _material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    _material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                    _material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                    _material.SetFloat("_ZWrite", 1f);                  // game text behind it that is drawn later stays hidden
                    _material.SetFloat("_Cull", 0f);
                    _material.SetFloat("_AlphaClip", 0f);
                    _material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    _material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    _material.DisableKeyword("_ALPHATEST_ON");
                    _material.SetOverrideTag("RenderType", "Transparent");
                    _material.SetShaderPassEnabled("DepthOnly", false);
                    _material.SetShaderPassEnabled("ShadowCaster", false);
                    _material.SetColor("_BaseColor", Color.white);
                }
                else if (_material.HasProperty("_Color")) _material.SetColor("_Color", Color.white);
                _material.SetTexture(TextureProperty, Picture);
                _material.renderQueue = 4900;                           // the last of the see-through things

                _mesh = new Mesh { name = _name, hideFlags = HideFlags.HideAndDontSave };
                Corners();
                _mesh.vertices = _corners;
                _mesh.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
                Color32 white = new Color32(255, 255, 255, 255);
                _mesh.colors32 = new[] { white, white, white, white };
                _mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                _mesh.RecalculateBounds();

                _go = Shapes.Thing(_name, _mesh, _material, null, 0);
                _whole = true;
                return true;
            }
            catch (Exception ex) { _say("The menu's picture could not be made (" + ex.Message + ")."); Destroy(); return false; }
        }

        private static Shader Pick(out bool premultiplied)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Unlit");
            premultiplied = s != null && s.isSupported;
            if (premultiplied) return s;
            foreach (string name in new[] { "UI/Default", "Sprites/Default", "Unlit/Transparent" }) { s = Shader.Find(name); if (s != null && s.isSupported) return s; }
            return null;
        }

        // A copy with smaller versions of itself, made on the graphics card, so text stays smooth further off and at an angle.
        private void MakeMips()
        {
            try
            {
                const GraphicsFormat format = GraphicsFormat.B8G8R8A8_SRGB;
                if ((SystemInfo.copyTextureSupport & CopyTextureSupport.TextureToRT) == 0 || !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render) || _texture.graphicsFormat != format) return;
                _mipped = new RenderTexture(_w, _h, 0, format)
                {
                    name = _name + ".Mips", useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, anisoLevel = 8, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
                };
                if (!_mipped.Create()) { UnityEngine.Object.Destroy(_mipped); _mipped = null; }
            }
            catch (Exception ex) { _say("The menu is drawn without its smaller versions (" + ex.Message + ")."); _mipped = null; }
        }

        /// <summary>Draws this after everything in the game world. The game's signs and name tags are drawn late and showed over the menu.</summary>
        public static void DrawLast(Renderer r)
        {
            if (r == null) return;
            // Some of the game's text sits on a sorting layer of its own, and a later layer is drawn after an earlier one whatever the order.
            try
            {
                SortingLayer[] layers = SortingLayer.layers;
                if (layers != null && layers.Length > 0)
                {
                    SortingLayer last = layers[0];
                    foreach (SortingLayer l in layers) if (l.value > last.value) last = l;
                    r.sortingLayerID = last.id;
                }
            }
            catch (Exception) { }
            r.sortingOrder = 32767;
        }

        /// <summary>A copy of its material for something laid over it. Yours to destroy.</summary>
        public Material OverlayMaterial()
        {
            Material m = new Material(_material) { name = _name + ".Over", hideFlags = HideFlags.HideAndDontSave };
            m.SetTexture(TextureProperty, null);
            m.renderQueue = _material.renderQueue + 1;
            return m;
        }

        /// <summary>White this solid, as an overlay material's colour or a pixel of its texture wants it.</summary>
        public Color White(float solid)
        {
            float c = !Premultiplied ? 1f : QualitySettings.activeColorSpace == ColorSpace.Linear ? Mathf.LinearToGammaSpace(solid) : solid;
            return new Color(c, c, c, solid);
        }
        public string ColourProperty { get { return Premultiplied ? "_BaseColor" : "_Color"; } }

        /// <summary>On the monitor a page pixel covers whole screen pixels: each takes exactly its own, with nothing mixed in from the next.</summary>
        public void SetExact(bool exact)
        {
            if (exact == _exact || _texture == null) return;
            _exact = exact;
            _texture.filterMode = exact ? FilterMode.Point : FilterMode.Bilinear;
            if (_mipped != null) _mipped.filterMode = exact ? FilterMode.Point : FilterMode.Trilinear;
        }

        public void SetWidth(float metres)
        {
            metres = Mathf.Clamp(metres, 0.05f, 5f);
            if (metres == WidthM) return;
            WidthM = metres;
            HeightM = metres * _h / _w;
            if (_mesh == null) return;
            Corners();
            _mesh.vertices = _corners;
            _mesh.RecalculateBounds();
        }

        private void Corners()
        {
            float x = WidthM * 0.5f, y = HeightM * 0.5f;
            _corners[0] = new Vector3(-x, -y, 0f); _corners[1] = new Vector3(-x, y, 0f); _corners[2] = new Vector3(x, y, 0f); _corners[3] = new Vector3(x, -y, 0f);
        }

        public void Show(bool on) { if (_go != null && _go.activeSelf != on) _go.SetActive(on); }

        // ------------------------------------------------------------------ the picture

        /// <summary>
        /// Sends rows [firstRow, endRow) of the picture to the graphics card; `bgra` is always the whole picture and is not changed.
        /// Pointing at the page redraws a few rows, and sending all of it every time costs frames in the headset.
        /// </summary>
        public void Upload(byte[] bgra, int firstRow, int endRow)
        {
            if (_texture == null || bgra == null || bgra.Length < _w * _h * 4) return;
            firstRow = Mathf.Max(0, firstRow); endRow = Mathf.Min(_h, endRow);
            int rows = endRow - firstRow;
            if (rows <= 0 && !_whole) return;
            if (_mipped != null && !_mipped.IsCreated()) { _whole = true; _mipped.Create(); }       // the graphics card lost it
            if (_whole || _bandsFailed || rows > _h / 2) { All(bgra); return; }
            try
            {
                int stride = _w * 4, tall = Mathf.Min(_h, (rows + 63) / 64 * 64);
                if (!_bands.TryGetValue(tall, out Texture2D band) || band == null)
                    _bands[tall] = band = new Texture2D(_w, tall, TextureFormat.BGRA32, false, false) { name = _name + ".Rows", hideFlags = HideFlags.HideAndDontSave };
                Copy(bgra, firstRow * stride, band.GetRawTextureData<byte>(), rows * stride);
                band.Apply(false, false);
                Graphics.CopyTexture(band, 0, 0, 0, 0, _w, rows, Picture, 0, 0, 0, firstRow);
                if (_mipped != null) _mipped.GenerateMips();
            }
            catch (Exception ex)
            {
                _say("Sending only the changed rows of the menu failed, sending all of it (" + ex.Message + ").");
                _bandsFailed = true;
                All(bgra);
            }
        }

        private void All(byte[] bgra)
        {
            Copy(bgra, 0, _texture.GetRawTextureData<byte>(), _w * _h * 4);
            _texture.Apply(false, false);
            _whole = false;
            if (_mipped == null) return;
            try { Graphics.CopyTexture(_texture, 0, 0, _mipped, 0, 0); _mipped.GenerateMips(); }
            catch (Exception ex)
            {
                _say("The menu is drawn without its smaller versions (" + ex.Message + ").");
                UnityEngine.Object.Destroy(_mipped);
                _mipped = null;
                _material.SetTexture(TextureProperty, _texture);
            }
        }

        private static void Copy(byte[] from, int at, NativeArray<byte> to, int length)
        {
            NativeArray<byte>.Copy(from, at, to, 0, length);
            if (_table != null) PanelMath.Blend(to.AsSpan().Slice(0, length), _table);
        }

        // ------------------------------------------------------------------ places on it

        /// <summary>Where a point of the world is on the picture: 0..1 from the left and from the top, and how far in front of it (metres, negative = behind).</summary>
        public void WorldToPage(Vector3 world, out float u, out float v, out float depth)
        {
            Vector3 p = _go.transform.InverseTransformPoint(world);
            u = p.x / WidthM + 0.5f; v = 0.5f - p.y / HeightM; depth = -p.z;
        }

        public Vector3 PageToWorld(float u, float v) { return _go.transform.TransformPoint(new Vector3((u - 0.5f) * WidthM, (0.5f - v) * HeightM, 0f)); }

        public void Destroy()
        {
            Shapes.Drop(_go); Shapes.Drop(_mesh); Shapes.Drop(_material); Shapes.Drop(_texture);
            if (_mipped != null) { _mipped.Release(); Shapes.Drop(_mipped); }
            foreach (Texture2D band in _bands.Values) Shapes.Drop(band);
            _bands.Clear();
            _go = null; _mesh = null; _material = null; _texture = null; _mipped = null;
            _whole = true; _exact = false;
        }
    }
}
