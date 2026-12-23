// A second monkey that looks like yours: see-through (you, while your body lies there) or solid (mirrors, the studio).
//
// It is a copy of the pattern the game makes every other player's monkey from, with everything but the look taken off:
// no game scripts, no hit shapes, no sound, no network. The pattern is copied while switched off, so none of its scripts
// ever wake up, not even for a frame. Nobody else can see a copy, and it cannot tag or be tagged.
// The arms are bent with the game's own arm maths, from the places of the hands.

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace MonkeyRagdoll
{
    internal sealed class MonkeyCopy
    {
        /// <summary>The copy's rig root; parent it where you like (a parent with scale -1,1,1 makes a mirror image).</summary>
        public Transform Root;

        // ---- the clean pattern, made once per game start
        private const int PRoot = 0, PHead = 1, PLeft = 2, PRight = 3, PHeadBone = 4, PTargetHead = 5, PTargetLeft = 6, PTargetRight = 7,
            PLUpper = 8, PLLower = 9, PLHand = 10, PRUpper = 11, PRLower = 12, PRHand = 13, PBody = 14, PSkin = 15, PFace = 16, Needed = 17, Joints = 18;
        private static GameObject _proto, _holder;
        private static int[][] _paths, _fingerPaths;                    // where each part sits under the copy, as child numbers
        private static Quaternion _initUL, _initLL, _initUR, _initLR, _bodyInit;
        private static readonly Quaternion[] _open = new Quaternion[Joints], _shut = new Quaternion[Joints];
        private static bool _failed;
        private static Shader _clear;
        private static bool _clearLooked, _clearUrp;

        // ---- this copy
        private Transform _head, _left, _right, _headBone, _targetHead, _targetLeft, _targetRight, _lUpper, _lLower, _lHand, _rUpper, _rLower, _rHand;
        private readonly Transform[] _fingers = new Transform[Joints];
        private readonly float[] _bent = { -1f, -1f, -1f, -1f, -1f, -1f };
        private Transform[] _joints;                                    // everything Like() carries over, in the same order in every copy
        private SkinnedMeshRenderer _skin;
        private bool _seeThrough, _ownFur;
        private Material _fur;                                          // made here: the see-through one, or a fur of its own colour
        private Material _depth;
        private VRRig _from;
        private Material _furSeen;

        // The game's own numbers (GorillaIKMgr): where the arm bones sit.
        private static readonly Vector3 UpperArmPos = new Vector3(0f, 0.1454885f, -0.02598158f), ForearmPos = new Vector3(0f, 0.4061671f, 0f), HandPos = new Vector3(0f, 0.3816895f, 0f);
        private static readonly Vector3 BodyPivot = new Vector3(0f, 0.011406422f, 1.6582015f);
        private static readonly Vector3 ShoulderL = new Vector3(-0.018300775f, -0.04206751f, 0.08612572f), ShoulderR = new Vector3(0.018300813f, -0.042066876f, 0.08613044f);
        private static readonly Quaternion ShoulderRotL = new Quaternion(-0.59150106f, 0.3665933f, 0.20795153f, 0.68738055f), ShoulderRotR = new Quaternion(-0.591501f, -0.3665933f, -0.20795153f, 0.6873807f);

        private const float ClearAlpha = 0.34f;

        /// <summary>A copy of this monkey, standing where the monkey is right now, shown. null = not possible in this game version (say tells why).</summary>
        public static MonkeyCopy Make(VRRig from, bool seeThrough, Transform parent, Action<string> say)
        {
            if (from == null || !Prepare(say)) return null;
            GameObject go = null;
            try
            {
                if (seeThrough && ClearShader() == null) { say?.Invoke("The see-through monkey cannot be drawn in this game version."); return null; }
                go = UnityEngine.Object.Instantiate(_proto, parent != null ? parent : _holder.transform, false);
                go.name = seeThrough ? "MonkeyRagdoll you (see-through)" : "MonkeyRagdoll copy";
                MonkeyCopy c = new MonkeyCopy { _from = from, _seeThrough = seeThrough };
                c.Find(go.transform);
                if (c._skin == null) { UnityEngine.Object.Destroy(go); say?.Invoke("A copy of your monkey has no fur in this game version."); return null; }
                if (seeThrough) c.MakeClear(from.playerColor);
                else c.Dress(from, say);
                if (!seeThrough) try { c.Hat(from); } catch (Exception ex) { say?.Invoke("The copy of your monkey goes without your hat (" + ex.Message + ")."); }
                c.AsNow(from);
                go.SetActive(true);
                return c;
            }
            catch (Exception ex)
            {
                if (go != null) UnityEngine.Object.Destroy(go);
                say?.Invoke("A copy of your monkey could not be made (" + ex.Message + ").");
                return null;
            }
        }

        /// <summary>Makes the clean pattern (the slow part, once per game start). Call it early so the first copy does not hitch.</summary>
        public static bool Prepare(Action<string> say)
        {
            if (_proto != null) return true;
            if (_failed) return false;
            GameObject go = null;
            try
            {
                VRRigCache cache = VRRigCache.Instance;
                if (cache == null) return false;                                        // the game is still loading: asked again later
                GameObject template = AccessTools.Field(typeof(VRRigCache), "rigTemplate")?.GetValue(cache) as GameObject;
                if (template == null) return Fail(say, "the game's monkey pattern was not found");
                bool wasOn = template.activeSelf;
                if (wasOn) template.SetActive(false);                                   // a copy of a switched-off object never wakes its scripts
                try { go = UnityEngine.Object.Instantiate(template); }
                finally { if (wasOn) template.SetActive(true); }
                go.SetActive(false);
                VRRig rig = go.GetComponentInChildren<VRRig>(true);
                GorillaIK ik = rig != null ? rig.GetComponent<GorillaIK>() : null;
                if (rig == null || ik == null) return Fail(say, "the pattern has no rig or no arms", go);

                Transform[] parts = new Transform[Needed];
                parts[PRoot] = rig.transform;
                parts[PHead] = rig.head?.rigTarget; parts[PLeft] = rig.leftHand?.rigTarget; parts[PRight] = rig.rightHand?.rigTarget;
                parts[PHeadBone] = ik.headBone; parts[PTargetHead] = ik.targetHead; parts[PTargetLeft] = ik.targetLeft; parts[PTargetRight] = ik.targetRight;
                parts[PLUpper] = ik.leftUpperArm; parts[PLLower] = ik.leftLowerArm; parts[PLHand] = ik.leftHand;
                parts[PRUpper] = ik.rightUpperArm; parts[PRLower] = ik.rightLowerArm; parts[PRHand] = ik.rightHand;
                parts[PBody] = ik.bodyBone;
                parts[PSkin] = rig.mainSkin != null ? rig.mainSkin.transform : null;
                parts[PFace] = rig.faceSkin != null ? rig.faceSkin.transform : null;
                for (int i = 0; i < PFace; i++)
                    if (parts[i] == null || !parts[i].IsChildOf(rig.transform)) return Fail(say, "part " + i + " of the pattern was not found", go);
                _initUL = ik.initialUpperLeft; _initLL = ik.initialLowerLeft; _initUR = ik.initialUpperRight; _initLR = ik.initialLowerRight;
                _bodyInit = ik.bodyBone.localRotation;

                // The fingers, read before the game's scripts go: which joints bend, and how far open and shut are.
                Transform[] fingers = new Transform[Joints];
                Finger(fingers, 0, rig.leftThumb); Finger(fingers, 3, rig.leftIndex); Finger(fingers, 6, rig.leftMiddle);
                Finger(fingers, 9, rig.rightThumb); Finger(fingers, 12, rig.rightIndex); Finger(fingers, 15, rig.rightMiddle);

                if (rig.transform != go.transform)
                {
                    GameObject rest = go;
                    go = rig.gameObject; go.SetActive(false);
                    go.transform.SetParent(null, false);
                    UnityEngine.Object.DestroyImmediate(rest);
                }
                Transform root = go.transform;
                // The pattern also holds the bodies for the headless and the skeleton look; the game switches them off when it wakes up, which never happens here.
                foreach (SkinnedMeshRenderer other in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (other.transform != parts[PSkin]) UnityEngine.Object.DestroyImmediate(other);
                foreach (Component text in go.GetComponentsInChildren<Component>(true))         // name tags
                    if (text != null && text.GetType().Namespace == "TMPro" && Array.TrueForAll(parts, p => p == null || !p.IsChildOf(text.transform))) UnityEngine.Object.DestroyImmediate(text.gameObject);
                int removed = Strip(go);
                // Switched-off branches (every hat and toy a monkey could wear) are not needed either.
                HashSet<Transform> keep = new HashSet<Transform>();
                foreach (Transform t in parts) for (Transform up = t; up != null; up = up.parent) keep.Add(up);
                foreach (Transform t in fingers) for (Transform up = t; up != null; up = up.parent) keep.Add(up);
                foreach (Transform t in parts[PSkin].GetComponent<SkinnedMeshRenderer>().bones) for (Transform up = t; up != null; up = up.parent) keep.Add(up);
                int cut = 0;
                Stack<Transform> stack = new Stack<Transform>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    Transform t = stack.Pop();
                    for (int i = t.childCount - 1; i >= 0; i--)
                    {
                        Transform child = t.GetChild(i);
                        if (!child.gameObject.activeSelf && !keep.Contains(child)) { UnityEngine.Object.DestroyImmediate(child.gameObject); cut++; }
                        else stack.Push(child);
                    }
                }
                foreach (Transform t in keep) if (t != null && t != root && t.IsChildOf(root) && !t.gameObject.activeSelf) t.gameObject.SetActive(true);

                // Nothing of the game may be left on it.
                foreach (Component c in go.GetComponentsInChildren<Component>(true))
                    if (c != null && !(c is Transform) && !(c is MeshFilter) && !(c is MeshRenderer) && !(c is SkinnedMeshRenderer)) return Fail(say, "a " + c.GetType().Name + " would not come off", go);

                _paths = new int[Needed][];
                for (int i = 0; i < Needed; i++) _paths[i] = parts[i] != null ? PathOf(root, parts[i]) : null;
                _fingerPaths = new int[Joints][];
                for (int i = 0; i < Joints; i++) _fingerPaths[i] = fingers[i] != null && fingers[i].IsChildOf(root) ? PathOf(root, fingers[i]) : null;
                _holder = new GameObject("MonkeyRagdoll copies");
                UnityEngine.Object.DontDestroyOnLoad(_holder);
                root.SetParent(_holder.transform, false);
                go.name = "MonkeyRagdoll pattern";
                _proto = go;
                say?.Invoke("Copies of your monkey are ready (" + removed + " game parts and " + cut + " unused branches taken off, " + go.GetComponentsInChildren<Transform>(true).Length + " objects left).");
                return true;
            }
            catch (Exception ex) { return Fail(say, ex.GetType().Name + ": " + ex.Message, go); }
        }

        private static bool Fail(Action<string> say, string why, GameObject go = null)
        {
            _failed = true;
            if (go != null) UnityEngine.Object.Destroy(go);
            say?.Invoke("No copies of your monkey in this game version: " + why + ".");
            return false;
        }

        // Takes everything off that is not the look. In rounds, last added first: some parts cannot go before the ones that need them.
        private static int Strip(GameObject go)
        {
            int removed = 0;
            for (int round = 0; round < 8; round++)
            {
                int before = removed;
                Component[] all = go.GetComponentsInChildren<Component>(true);
                for (int i = all.Length - 1; i >= 0; i--)
                {
                    Component c = all[i];
                    if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer || c is SkinnedMeshRenderer) continue;
                    try { UnityEngine.Object.DestroyImmediate(c); } catch { }
                    if (c == null) removed++;
                }
                if (removed == before) break;
            }
            return removed;
        }

        private static void Finger(Transform[] bones, int at, VRMap map)
        {
            for (int j = 0; j < 3; j++) _open[at + j] = _shut[at + j] = Quaternion.identity;
            if (map is VRMapThumb t)
            {
                bones[at] = t.fingerBone1; bones[at + 1] = t.fingerBone2;
                Bend(at, t.startingAngle1, t.closedAngle1); Bend(at + 1, t.startingAngle2, t.closedAngle2);
            }
            else if (map is VRMapIndex i)
            {
                bones[at] = i.fingerBone1; bones[at + 1] = i.fingerBone2; bones[at + 2] = i.fingerBone3;
                Bend(at, i.startingAngle1, i.closedAngle1); Bend(at + 1, i.startingAngle2, i.closedAngle2); Bend(at + 2, i.startingAngle3, i.closedAngle3);
            }
            else if (map is VRMapMiddle m)
            {
                bones[at] = m.fingerBone1; bones[at + 1] = m.fingerBone2; bones[at + 2] = m.fingerBone3;
                Bend(at, m.startingAngle1, m.closedAngle1); Bend(at + 1, m.startingAngle2, m.closedAngle2); Bend(at + 2, m.startingAngle3, m.closedAngle3);
            }
        }
        private static void Bend(int at, Vector3 open, Vector3 shut) { _open[at] = Quaternion.Euler(open); _shut[at] = Quaternion.Euler(shut); }

        private static int[] PathOf(Transform root, Transform t)
        {
            List<int> path = new List<int>();
            for (; t != null && t != root; t = t.parent) path.Insert(0, t.GetSiblingIndex());
            return path.ToArray();
        }

        private static Transform At(Transform root, int[] path)
        {
            if (path == null) return null;
            Transform t = root;
            foreach (int i in path) { if (i >= t.childCount) return null; t = t.GetChild(i); }
            return t;
        }

        private void Find(Transform root)
        {
            Root = root;
            Transform[] p = new Transform[Needed];
            for (int i = 0; i < Needed; i++) p[i] = At(root, _paths[i]);
            _head = p[PHead]; _left = p[PLeft]; _right = p[PRight];
            _headBone = p[PHeadBone]; _targetHead = p[PTargetHead]; _targetLeft = p[PTargetLeft]; _targetRight = p[PTargetRight];
            _lUpper = p[PLUpper]; _lLower = p[PLLower]; _lHand = p[PLHand]; _rUpper = p[PRUpper]; _rLower = p[PRLower]; _rHand = p[PRHand];
            for (int i = 0; i < Joints; i++) _fingers[i] = At(root, _fingerPaths[i]);
            _skin = p[PSkin] != null ? p[PSkin].GetComponent<SkinnedMeshRenderer>() : null;
            List<Transform> all = new List<Transform> { _head, _left, _right, _headBone, _lUpper, _lLower, _lHand, _rUpper, _rLower, _rHand };
            all.AddRange(_fingers);
            _joints = all.ToArray();
        }

        // ------------------------------------------------------------------ how it looks

        private static Shader ClearShader()
        {
            if (_clearLooked) return _clear;
            _clearLooked = true;
            _clear = Shader.Find("Universal Render Pipeline/Unlit");
            _clearUrp = _clear != null;
            if (_clear == null) _clear = Shader.Find("Hidden/Internal-Colored");
            return _clear;
        }

        // depth: draws nothing you can see, only how far away the surface is.
        private static Material Glass(bool depth)
        {
            Material m = new Material(ClearShader()) { hideFlags = HideFlags.HideAndDontSave };
            BlendMode src = depth ? BlendMode.Zero : BlendMode.SrcAlpha, dst = depth ? BlendMode.One : BlendMode.OneMinusSrcAlpha;
            if (_clearUrp)
            {
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)src); m.SetFloat("_DstBlend", (float)dst);
                m.SetFloat("_SrcBlendAlpha", (float)(depth ? BlendMode.Zero : BlendMode.One)); m.SetFloat("_DstBlendAlpha", (float)dst);
                m.SetFloat("_ZWrite", depth ? 1f : 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetShaderPassEnabled("DepthOnly", false);
                m.SetShaderPassEnabled("ShadowCaster", false);
            }
            else
            {
                m.SetInt("_SrcBlend", (int)src); m.SetInt("_DstBlend", (int)dst);
                m.SetInt("_ZWrite", depth ? 1 : 0); m.SetInt("_ZTest", (int)CompareFunction.LessEqual); m.SetInt("_Cull", (int)CullMode.Back);
            }
            m.renderQueue = depth ? 4949 : 4950;                        // after the menu: it shows through your arm instead of being cut by it
            return m;
        }

        // Your see-through self: the fur only, in one flat colour, without the head (it would sit around your eyes).
        private void MakeClear(Color fur)
        {
            foreach (Renderer r in Root.GetComponentsInChildren<Renderer>(true)) if (r != _skin) UnityEngine.Object.DestroyImmediate(r);
            _fur = Glass(false); _depth = Glass(true);
            // Only the nearest surface shows: the body is drawn once without colour, which marks how far away it is, then in
            // colour where it is that near. Without this the chest shows through the arm and the back through the chest.
            Transform st = _skin.transform;
            GameObject go = new GameObject("depth first") { layer = _skin.gameObject.layer };
            go.transform.SetParent(st.parent, false);
            go.transform.localPosition = st.localPosition; go.transform.localRotation = st.localRotation; go.transform.localScale = st.localScale;
            SkinnedMeshRenderer first = go.AddComponent<SkinnedMeshRenderer>();
            first.sharedMesh = _skin.sharedMesh; first.bones = _skin.bones; first.rootBone = _skin.rootBone; first.localBounds = _skin.localBounds;
            first.updateWhenOffscreen = _skin.updateWhenOffscreen;
            Plain(first, _depth); Plain(_skin, _fur);
            _skin.enabled = true;
            Colour(fur, ClearAlpha);
            ShowHead(false);
        }

        private void Plain(SkinnedMeshRenderer r, Material m)
        {
            Material[] all = new Material[Mathf.Max(1, r.sharedMesh != null ? r.sharedMesh.subMeshCount : 1)];
            for (int i = 0; i < all.Length; i++) all[i] = m;
            r.sharedMaterials = all;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            // The game's signs and name tags sit on a later sorting layer: go on the last one there is.
            SortingLayer[] layers = SortingLayer.layers;
            if (layers != null && layers.Length > 0)
            {
                SortingLayer last = layers[0];
                foreach (SortingLayer l in layers) if (l.value > last.value) last = l;
                r.sortingLayerID = last.id;
            }
            r.sortingOrder = 32767;
        }

        // A solid copy wears what your monkey wears now: the same fur, face, chest, and plain hats and items.
        private void Dress(VRRig from, Action<string> say)
        {
            SkinnedMeshRenderer own = from.mainSkin;
            if (own != null)
            {
                // Some outfits change the body's mesh; it fits when it hangs on the same bones.
                if (own.sharedMesh != null && own.sharedMesh != _skin.sharedMesh && own.bones.Length == _skin.bones.Length && SameBones(own.bones, _skin.bones)) _skin.sharedMesh = own.sharedMesh;
                Wear();
            }
            _skin.enabled = true;
            Transform face = At(Root, _paths[PFace]);
            MeshRenderer mine = face != null ? face.GetComponent<MeshRenderer>() : null;
            if (mine != null && from.faceSkin != null)
            {
                mine.sharedMaterials = from.faceSkin.sharedMaterials;
                MeshFilter a = mine.GetComponent<MeshFilter>(), b = from.faceSkin.GetComponent<MeshFilter>();
                if (a != null && b != null && b.sharedMesh != null) a.sharedMesh = b.sharedMesh;
                mine.enabled = true;
            }
            try { Items(from); }
            catch (Exception ex) { say?.Invoke("The copy of your monkey goes without your hats and items (" + ex.Message + ")."); }
        }

        private static bool SameBones(Transform[] a, Transform[] b)
        {
            for (int i = 0; i < a.Length; i++) if (a[i] == null || b[i] == null || a[i].name != b[i].name) return false;
            return true;
        }

        // The fur your monkey has right now (lava, frozen, painted): the game's own material, only looked at, never changed.
        private void Wear()
        {
            _furSeen = _from.mainSkin.sharedMaterial;
            Material[] all = _from.mainSkin.sharedMaterials;
            if (_ownFur && all.Length > 0) all[0] = _fur;
            _skin.sharedMaterials = all;
        }

        // Hats, badges, things in your hands: a plain copy of each solid shape, hung on the same bone. Cloth that bends with
        // the body, particles and texts are left out.
        private void Items(VRRig from)
        {
            GorillaIK ik = from.GetComponent<GorillaIK>();
            if (ik == null) return;
            Dictionary<Transform, Transform> bones = new Dictionary<Transform, Transform>();
            void Pair(Transform theirs, Transform here) { if (theirs != null && here != null) bones[theirs] = here; }
            Pair(ik.headBone, _headBone); Pair(ik.bodyBone, At(Root, _paths[PBody]));
            Pair(ik.leftUpperArm, _lUpper); Pair(ik.leftLowerArm, _lLower); Pair(ik.leftHand, _lHand);
            Pair(ik.rightUpperArm, _rUpper); Pair(ik.rightLowerArm, _rLower); Pair(ik.rightHand, _rHand);
            HashSet<Mesh> have = new HashSet<Mesh>();
            foreach (MeshFilter f in Root.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) have.Add(f.sharedMesh);
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            int made = 0;
            foreach (MeshRenderer r in from.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (made >= 60) break;
                if (r == null || !r.enabled || r == from.faceSkin) continue;
                MeshFilter f = r.GetComponent<MeshFilter>();
                Mesh mesh = f != null ? f.sharedMesh : null;
                if (mesh == null || have.Contains(mesh) || r.sharedMaterial == null) continue;
                bool text = false;
                foreach (Component c in r.GetComponents<Component>()) if (c != null && c.GetType().Namespace == "TMPro") { text = true; break; }
                if (text) continue;
                Transform bone = null, there = null;
                for (Transform up = r.transform; up != null && up != from.transform; up = up.parent) if (bones.TryGetValue(up, out there)) { bone = up; break; }
                if (bone == null) continue;
                GameObject go = new GameObject("worn " + r.name) { layer = _skin.gameObject.layer };
                Transform t = go.transform, rt = r.transform;
                t.SetParent(there, false);
                t.localPosition = bone.InverseTransformPoint(rt.position);
                t.localRotation = Quaternion.Inverse(bone.rotation) * rt.rotation;
                Vector3 big = rt.lossyScale, by = bone.lossyScale;
                t.localScale = new Vector3(Over(big.x, by.x), Over(big.y, by.y), Over(big.z, by.z));
                Same(go, r, mesh, block);
                made++;
            }
        }

        // What you have on your head hangs on your camera, not on your monkey: the game leaves the one on the monkey off for you
        // (the others do see it there). It goes on the copy's head, where it sits when you look out of your own monkey. Worked out
        // on the copy itself, standing by itself in a plain pose: your own monkey may be anywhere just now, and a mirror turns sides round.
        private void Hat(VRRig from)
        {
            GorillaLocomotion.GTPlayer you = GorillaLocomotion.GTPlayer.Instance;
            VRMap head = from.head;
            Transform worn = you != null ? you.CosmeticsHeadTarget : null, look = head != null && head.overrideTarget != null ? head.overrideTarget : you != null && you.mainCamera != null ? you.mainCamera.transform : null;
            if (worn == null || head == null || look == null) return;
            List<MeshRenderer> all = new List<MeshRenderer>();
            float s = Mathf.Clamp(from.scaleFactor, 0.05f, 20f);
            foreach (MeshRenderer r in worn.GetComponentsInChildren<MeshRenderer>(false))
            {
                MeshFilter f = r != null && r.enabled ? r.GetComponent<MeshFilter>() : null;
                if (f == null || f.sharedMesh == null || r.sharedMaterial == null || all.Count >= 30) continue;
                if (r.bounds.size.magnitude > 1.6f * s || (r.bounds.center - look.position).magnitude > 0.8f * s) continue;          // a haze before your eyes or so, no hat
                all.Add(r);
            }
            if (all.Count == 0) return;
            Transform home = Root.parent;
            Root.SetParent(null, false);
            try
            {
                Quaternion tilt = Quaternion.Euler(head.trackingRotationOffset);        // the eyes look straight ahead: this is the head's turn then
                Vector3 at = HeadStands * s, eyes = at - tilt * head.trackingPositionOffset * s;
                Pose(Vector3.zero, Quaternion.identity, at, tilt, new Vector3(-0.3f, -0.3f, 0.2f) * s, Quaternion.identity, new Vector3(0.3f, -0.3f, 0.2f) * s, Quaternion.identity, s, null);
                Quaternion back = Quaternion.Inverse(look.rotation);
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                foreach (MeshRenderer r in all)
                {
                    Transform t = new GameObject("worn " + r.name) { layer = _skin.gameObject.layer }.transform;
                    t.SetParent(_headBone, false);
                    t.SetPositionAndRotation(eyes + back * (r.transform.position - look.position), back * r.transform.rotation);
                    Vector3 big = r.transform.lossyScale, by = _headBone.lossyScale;
                    t.localScale = new Vector3(Over(big.x, by.x), Over(big.y, by.y), Over(big.z, by.z));
                    Same(t.gameObject, r, r.GetComponent<MeshFilter>().sharedMesh, block);
                    Hats++;
                }
            }
            finally { Root.SetParent(home, false); }
        }
        private static readonly Vector3 HeadStands = new Vector3(0f, 0.0082f, -0.0114f);          // the head's place on a standing monkey, from its root (measured in the game)
        public int Hats { get; private set; }

        private static void Same(GameObject go, MeshRenderer r, Mesh mesh, MaterialPropertyBlock block)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer nr = go.AddComponent<MeshRenderer>();
            nr.sharedMaterials = r.sharedMaterials;
            nr.shadowCastingMode = r.shadowCastingMode; nr.receiveShadows = r.receiveShadows;
            if (r.HasPropertyBlock()) { r.GetPropertyBlock(block); nr.SetPropertyBlock(block); }
        }
        private static float Over(float a, float b) { return Mathf.Abs(b) > 1e-5f ? a / b : a; }

        /// <summary>See-through: the flat colour and how solid it is. Solid: a fur of its own in this colour (alpha is not used).</summary>
        public void Colour(Color fur, float alpha)
        {
            if (Root == null) return;
            if (_seeThrough)
            {
                fur.a = Mathf.Clamp01(alpha);
                if (_fur != null) _fur.SetColor(_clearUrp ? "_BaseColor" : "_Color", fur);
                return;
            }
            if (!_ownFur)
            {
                Material basis = _from != null && _from.myDefaultSkinMaterialInstance != null ? _from.myDefaultSkinMaterialInstance : _skin.sharedMaterial;
                if (basis == null) return;
                _fur = new Material(basis) { hideFlags = HideFlags.HideAndDontSave };
                _ownFur = true;
            }
            _fur.color = fur;
            Material[] all = _skin.sharedMaterials;
            if (all.Length > 0) { all[0] = _fur; _skin.sharedMaterials = all; }
        }

        public void ShowHead(bool on) { if (_headBone != null) _headBone.localScale = on ? Vector3.one : Vector3.one * 0.001f; }
        public void Show(bool on) { if (Root != null && Root.gameObject.activeSelf != on) Root.gameObject.SetActive(on); }
        public bool Shown { get { return Root != null && Root.gameObject.activeSelf; } }

        public void Destroy()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root.gameObject);
            if (_fur != null) UnityEngine.Object.Destroy(_fur);
            if (_depth != null) UnityEngine.Object.Destroy(_depth);
            Root = null; _fur = _depth = null; _from = null;
        }

        // ------------------------------------------------------------------ how it stands

        /// <summary>World places, like the rig's own targets. fingers: thumb, index, middle left, then right (0..1), or null.</summary>
        public void Pose(Vector3 body, Quaternion bodyTurn, Vector3 head, Quaternion headTurn, Vector3 left, Quaternion leftTurn, Vector3 right, Quaternion rightTurn, float scale, float[] fingers)
        {
            if (Root == null) return;
            Root.localScale = Vector3.one * scale;
            Root.SetPositionAndRotation(body, bodyTurn);
            _head.SetPositionAndRotation(head, headTurn);
            _left.SetPositionAndRotation(left, leftTurn);
            _right.SetPositionAndRotation(right, rightTurn);
            Arms();
            if (fingers != null) Fingers(fingers);
            Fresh();
        }

        /// <summary>The same pose as another copy, joint for joint, in this one's own parent (so it works under a mirrored parent).</summary>
        public void Like(MonkeyCopy other)
        {
            if (Root == null || other == null || other.Root == null) return;
            other.Root.GetLocalPositionAndRotation(out Vector3 at, out Quaternion turn);
            Root.SetLocalPositionAndRotation(at, turn);
            Root.localScale = other.Root.localScale;
            for (int i = 0; i < _joints.Length; i++)
            {
                Transform a = other._joints[i], b = _joints[i];
                if (a == null || b == null) continue;
                a.GetLocalPositionAndRotation(out at, out turn);
                b.SetLocalPositionAndRotation(at, turn);
            }
            Array.Copy(other._bent, _bent, _bent.Length);
            Fresh();
        }

        // Lava on, lava off: a solid copy changes its fur with you.
        private void Fresh()
        {
            if (!_seeThrough && _from != null && _from.mainSkin != null && _from.mainSkin.sharedMaterial != _furSeen) Wear();
        }

        // As the monkey stands right now, so a new copy is never seen in the pattern's own pose.
        private void AsNow(VRRig from)
        {
            if (from.head?.rigTarget == null || from.leftHand?.rigTarget == null || from.rightHand?.rigTarget == null) return;
            from.transform.GetPositionAndRotation(out Vector3 p, out Quaternion q);
            from.head.rigTarget.GetPositionAndRotation(out Vector3 hp, out Quaternion hq);
            from.leftHand.rigTarget.GetPositionAndRotation(out Vector3 lp, out Quaternion lq);
            from.rightHand.rigTarget.GetPositionAndRotation(out Vector3 rp, out Quaternion rq);
            Pose(p, q, hp, hq, lp, lq, rp, rq, Mathf.Clamp(from.scaleFactor, 0.05f, 20f), new float[6]);
        }

        private void Fingers(float[] to)
        {
            for (int f = 0; f < 6 && f < to.Length; f++)
            {
                float bend = Mathf.Clamp01(to[f]);
                if (Mathf.Abs(bend - _bent[f]) < 0.002f) continue;
                _bent[f] = bend;
                for (int j = f * 3; j < f * 3 + 3; j++) if (_fingers[j] != null) _fingers[j].localRotation = Quaternion.Lerp(_open[j], _shut[j], bend);
            }
        }

        // The game's arm maths (GorillaIKMgr, the plain kind), then its way of placing the bones.
        private void Arms()
        {
            Arm(_initUL, _initLL, _lUpper.parent.InverseTransformPoint(_targetLeft.position), ShoulderL, ShoulderRotL, out Quaternion upperL, out Quaternion lowerL, out Vector3 handL);
            Arm(_initUR, _initLR, _rUpper.parent.InverseTransformPoint(_targetRight.position), ShoulderR, ShoulderRotR, out Quaternion upperR, out Quaternion lowerR, out Vector3 handR);
            _lUpper.localRotation = upperL; _lLower.localRotation = lowerL;
            _rUpper.localRotation = upperR; _rLower.localRotation = lowerR;
            _headBone.rotation = _targetHead.rotation;
            _lHand.rotation = _targetLeft.rotation; _lHand.localPosition = handL;
            _rHand.rotation = _targetRight.rotation; _rHand.localPosition = handR;
        }

        private static void Arm(Quaternion initUpper, Quaternion initLower, Vector3 target, Vector3 shoulder, Quaternion shoulderRot, out Quaternion upper, out Quaternion lower, out Vector3 hand)
        {
            Vector3 a = UpperArmPos;
            Quaternion both = initUpper * initLower;
            Vector3 elbow = a + initUpper * ForearmPos;
            Vector3 wrist = elbow + both * HandPos;
            const float tiny = 0.001f;
            float upperLen = (a - elbow).magnitude, lowerLen = (elbow - wrist).magnitude, max = upperLen + lowerLen - tiny;
            Vector3 toWrist = (wrist - a).normalized, toElbow = (elbow - a).normalized, elbowToWrist = (wrist - elbow).normalized, toTarget = (target - a).normalized;
            float reach = Mathf.Clamp((target - a).magnitude, tiny, max);
            float restShoulder = Mathf.Acos(Mathf.Clamp(Vector3.Dot(toWrist, toElbow), -1f, 1f));
            float restElbow = Mathf.Acos(Mathf.Clamp(Vector3.Dot(-toElbow, elbowToWrist), -1f, 1f));
            float swing = Mathf.Acos(Mathf.Clamp(Vector3.Dot(toWrist, toTarget), -1f, 1f));
            float wantShoulder = Mathf.Acos(Mathf.Clamp((lowerLen * lowerLen - upperLen * upperLen - reach * reach) / (-2f * upperLen * reach), -1f, 1f));
            float wantElbow = Mathf.Acos(Mathf.Clamp((reach * reach - upperLen * upperLen - lowerLen * lowerLen) / (-2f * upperLen * lowerLen), -1f, 1f));
            Vector3 bendAxis = Vector3.Cross(toWrist, toElbow).normalized, swingAxis = Vector3.Cross(toWrist, toTarget).normalized;
            Quaternion bendUpper = Quaternion.AngleAxis((wantShoulder - restShoulder) * Mathf.Rad2Deg, Quaternion.Inverse(initUpper) * bendAxis);
            Quaternion bendLower = Quaternion.AngleAxis((wantElbow - restElbow) * Mathf.Rad2Deg, Quaternion.Inverse(both) * bendAxis);
            Quaternion swingUpper = Quaternion.AngleAxis(swing * Mathf.Rad2Deg, Quaternion.Inverse(initUpper) * swingAxis);
            upper = initUpper * swingUpper * bendUpper;
            lower = initLower * bendLower;
            Quaternion atShoulder = _bodyInit * shoulderRot, atUpper = atShoulder * upper, atLower = atUpper * lower;
            hand = BodyPivot + _bodyInit * shoulder + atShoulder * UpperArmPos + atUpper * ForearmPos + atLower * HandPos;
        }

        // ---- for the self-test
        internal Vector3 LeftHand { get { return _lHand.position; } }
        internal Vector3 RightHand { get { return _rHand.position; } }
        internal Vector3 HeadAt { get { return _headBone.position; } }
        internal int Drawn { get { int n = 0; foreach (Renderer r in Root.GetComponentsInChildren<Renderer>(false)) if (r.enabled) n++; return n; } }
        internal string Alive { get { foreach (Component c in Root.GetComponentsInChildren<Component>(true)) if (c is Behaviour || c is Collider || c is Rigidbody) return c.GetType().Name; return null; } }
    }
}
