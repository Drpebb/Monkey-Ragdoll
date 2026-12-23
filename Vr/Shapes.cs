// The small flat and round things around the menu: the bar, the corner, the dots.
using System.Collections.Generic;
using UnityEngine;

namespace MonkeyRagdoll
{
    internal static class Shapes
    {
        public static GameObject Empty(string name, Transform parent)
        {
            GameObject g = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            if (parent != null) g.transform.SetParent(parent, false); else Object.DontDestroyOnLoad(g);
            return g;
        }

        /// <summary>Something drawn after the game world, without shadows. Starts hidden.</summary>
        public static GameObject Thing(string name, Mesh mesh, Material m, Transform parent, int layer)
        {
            GameObject g = Empty(name, parent);
            g.layer = layer;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            Dress(g.AddComponent<MeshRenderer>(), m);
            g.SetActive(false);
            return g;
        }

        public static void Dress(Renderer r, Material m)
        {
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic = false;
            Surface.DrawLast(r);
        }

        public static void Drop(Object o) { if (o != null) Object.Destroy(o); }

        /// <summary>A ball one metre across. (The game's own way of making one brings a solid ball into the map for a moment.)</summary>
        public static Mesh Ball(string name)
        {
            const int around = 16, down = 10;
            List<Vector3> v = new List<Vector3>(); List<int> tri = new List<int>();
            for (int y = 0; y <= down; y++)
                for (int x = 0; x <= around; x++)
                {
                    float a = Mathf.PI * y / down, b = 2f * Mathf.PI * x / around;
                    v.Add(new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Cos(a), Mathf.Sin(a) * Mathf.Sin(b)) * 0.5f);
                    if (y == down || x == around) continue;
                    int i = y * (around + 1) + x, k = i + around + 1;
                    tri.Add(i); tri.Add(i + 1); tri.Add(k); tri.Add(k); tri.Add(i + 1); tri.Add(k + 1);
                }
            return Made(name, v, tri);
        }

        /// <summary>A level stroke with round ends.</summary>
        public static Mesh Stroke(string name, float wide, float thick)
        {
            float r = thick * 0.5f, half = wide * 0.5f - r;
            List<Vector3> v = new List<Vector3> { Vector3.zero };
            for (int end = 0; end < 2; end++)
                for (int i = 0; i <= 12; i++)
                {
                    float w = Mathf.PI * ((end == 0 ? 0.5f : -0.5f) + i / 12f);
                    v.Add(new Vector3((end == 0 ? -half : half) + Mathf.Cos(w) * r, Mathf.Sin(w) * r, 0f));
                }
            List<int> tri = new List<int>();
            for (int i = 1; i < v.Count; i++) { tri.Add(0); tri.Add(i == v.Count - 1 ? 1 : i + 1); tri.Add(i); }
            return Made(name, v, tri);
        }

        /// <summary>A bent stroke with round ends; the angles in degrees, 0 = right, -90 = down.</summary>
        public static Mesh Arc(string name, float radius, float thick, float from, float to)
        {
            const int n = 24;
            List<Vector3> v = new List<Vector3>(); List<int> tri = new List<int>();
            for (int i = 0; i <= n; i++)
            {
                float w = Mathf.Lerp(from, to, i / (float)n) * Mathf.Deg2Rad;
                Vector3 d = new Vector3(Mathf.Cos(w), Mathf.Sin(w), 0f);
                v.Add(d * (radius - thick * 0.5f)); v.Add(d * (radius + thick * 0.5f));
                if (i > 0) { int k = i * 2; tri.AddRange(new[] { k - 2, k, k - 1, k - 1, k, k + 1 }); }
            }
            // Half circles, so nothing is drawn twice (a see-through part drawn twice is twice as solid).
            for (int end = 0; end < 2; end++)
            {
                float w = (end == 0 ? from : to) * Mathf.Deg2Rad, begin = end == 1 ? w : w - Mathf.PI;
                Vector3 c = new Vector3(Mathf.Cos(w), Mathf.Sin(w), 0f) * radius;
                int first = v.Count;
                v.Add(c);
                for (int i = 0; i <= 10; i++) { float q = begin + Mathf.PI * i / 10f; v.Add(c + new Vector3(Mathf.Cos(q), Mathf.Sin(q), 0f) * thick * 0.5f); }
                for (int i = 1; i <= 10; i++) { tri.Add(first); tri.Add(first + i + 1); tri.Add(first + i); }
            }
            return Made(name, v, tri);
        }

        private static Mesh Made(string name, List<Vector3> v, List<int> tri)
        {
            Mesh m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(v);
            Vector2[] uv = new Vector2[v.Count]; Color32[] white = new Color32[v.Count];
            for (int i = 0; i < uv.Length; i++) { uv[i] = new Vector2(0.5f, 0.5f); white[i] = new Color32(255, 255, 255, 255); }
            m.uv = uv; m.colors32 = white;
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
