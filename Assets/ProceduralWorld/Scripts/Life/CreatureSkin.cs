using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // v2: ONE smooth skinned mesh lofted along the body graph; bones = the part rigidbody transforms so the
    // hinge undulation deforms a continuous surface. A tapered capped TUBE along an axial spine (with
    // interleaved mid-rings for smoothness), leaf fins for Surface parts, capped ellipsoids for branch
    // Segments. Returns false (caller keeps the Phase-1 ellipsoids) on a degenerate graph or failure.
    public static class CreatureSkin
    {
        const int RING = 20;   // radial verts per cross-section ring. 10 read as straight-edged facets on elliptical
                               // sections; 20 gives a smooth silhouette. Render-only (mesh loft), byte-neutral to the sim.

        // Reused per build so a spawn doesn't allocate (the per-spawn new-mesh + new-lists GC was the fps stutter).
        static readonly List<Vector3> _V = new List<Vector3>(256);
        static readonly List<Vector3> _Nn = new List<Vector3>(256);
        static readonly List<int> _T = new List<int>(1024);
        static readonly List<BoneWeight> _W = new List<BoneWeight>(256);
        static readonly Stack<Mesh> _pool = new Stack<Mesh>();

        // Return a culled avatar's mesh to the pool instead of GC'ing it.
        public static void Return(Mesh m)
        {
            if (m == null) return;
            m.Clear();
            if (_pool.Count < 64) _pool.Push(m); else Object.Destroy(m);
        }

        public static bool Build(List<PartBuild> builds, Transform root, Material mat, out SkinnedMeshRenderer smr)
        {
            smr = null;
            if (builds == null || builds.Count < 2) return false;
            try
            {
                int n = builds.Count;
                var bones = new Transform[n];
                var bind = new Matrix4x4[n];
                Matrix4x4 meshL2W = root.localToWorldMatrix;   // verts authored in root-local space; bindpose maps bone->root-local
                for (int i = 0; i < n; i++) { bones[i] = builds[i].xf; bind[i] = bones[i].worldToLocalMatrix * meshL2W; }

                var spine = AxialSpine(builds);
                if (spine.Count < 2) return false;
                var onSpine = new HashSet<int>(spine);

                var V = _V; var Nn = _Nn; var T = _T; var W = _W;
                V.Clear(); Nn.Clear(); T.Clear(); W.Clear();   // reuse scratch lists, no per-spawn alloc

                // ---- stations along the spine ----
                int m = spine.Count;
                var pos = new Vector3[m]; var rot = new Quaternion[m]; var rx = new float[m]; var ry = new float[m]; var bidx = new int[m];
                for (int s = 0; s < m; s++)
                {
                    int idx = spine[s]; var g = builds[idx].gene; var bt = bones[idx];
                    bidx[s] = idx; pos[s] = bt.position; rot[s] = bt.rotation;
                    rx[s] = Mathf.Max(0.07f, g.size.x * 0.5f);
                    ry[s] = Mathf.Max(0.07f, (g.type == PartType.Surface ? 0.07f : g.size.y) * 0.5f);
                }
                // ---- interleaved rings (station + midpoint) for a smooth tube ----
                var rc = new List<Vector3>(); var rr = new List<Quaternion>(); var rX = new List<float>(); var rY = new List<float>(); var rW = new List<BoneWeight>();
                for (int s = 0; s < m; s++)
                {
                    rc.Add(pos[s]); rr.Add(rot[s]); rX.Add(rx[s]); rY.Add(ry[s]); rW.Add(W1(bidx[s]));
                    if (s < m - 1)
                    {
                        rc.Add((pos[s] + pos[s + 1]) * 0.5f); rr.Add(Quaternion.Slerp(rot[s], rot[s + 1], 0.5f));
                        rX.Add((rx[s] + rx[s + 1]) * 0.5f); rY.Add((ry[s] + ry[s + 1]) * 0.5f); rW.Add(W2(bidx[s], bidx[s + 1]));
                    }
                }
                int R = rc.Count, prev = -1;
                for (int ri = 0; ri < R; ri++)
                {
                    float t = R > 1 ? ri / (float)(R - 1) : 0f, prof = Taper(t);
                    int rs = EmitRing(V, Nn, W, root, rc[ri], rr[ri], rX[ri] * prof, rY[ri] * prof, rW[ri]);
                    if (prev >= 0) Stitch(T, prev, rs);
                    prev = rs;
                }
                // ---- nose + tail caps (close the tube to a point) ----
                Vector3 headDir = (pos[0] - pos[1]).normalized; if (headDir.sqrMagnitude < 1e-4f) headDir = rot[0] * Vector3.forward;
                Vector3 tailDir = (pos[m - 1] - pos[m - 2]).normalized; if (tailDir.sqrMagnitude < 1e-4f) tailDir = rot[m - 1] * Vector3.back;
                int noseTip = Tip(V, Nn, W, root, pos[0] + headDir * rx[0] * 1.3f, headDir, W1(bidx[0]));
                int tailTip = Tip(V, Nn, W, root, pos[m - 1] + tailDir * rx[m - 1] * 1.3f, tailDir, W1(bidx[m - 1]));
                CapFan(T, noseTip, 0, true);
                CapFan(T, tailTip, (R - 1) * RING, false);

                // ---- appendages ----
                for (int i = 0; i < n; i++)
                {
                    if (onSpine.Contains(i)) continue;
                    var g = builds[i].gene; var bt = bones[i];
                    if (g.type == PartType.Surface) Fin(V, Nn, T, W, root, bt, g, W1(i));
                    else EmitBlob(V, Nn, T, W, root, bt, g, W1(i));
                }
                if (T.Count < 3) return false;

                var mesh = _pool.Count > 0 ? _pool.Pop() : new Mesh { name = "CreatureSkin" };   // reuse a pooled mesh, no per-spawn alloc
                mesh.indexFormat = V.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                mesh.SetVertices(V); mesh.SetNormals(Nn); mesh.SetTriangles(T, 0);
                mesh.boneWeights = W.ToArray(); mesh.bindposes = bind;
                mesh.RecalculateBounds();

                smr = root.gameObject.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh; smr.bones = bones; smr.rootBone = bones[0]; smr.sharedMaterial = mat;
                smr.updateWhenOffscreen = false;                                 // perf: no per-frame CPU bounds recompute
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 300f);   // generous static bounds (bones stay within ~2*nearRadius of the spawn root) -> never false-culls
                return true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"CreatureSkin failed -> per-part fallback: {ex.Message}");
                if (smr != null) { Object.Destroy(smr); smr = null; }
                return false;
            }
        }

        // 0=nose .. 1=tail. Rounded, fuller toward the front, tapering tail (caps close the ends).
        static float Taper(float t) => Mathf.Lerp(0.28f, 1f, Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Clamp01(t), 0.62f)));

        static BoneWeight W1(int i) => new BoneWeight { boneIndex0 = i, weight0 = 1f };
        static BoneWeight W2(int a, int b) => new BoneWeight { boneIndex0 = a, weight0 = 0.5f, boneIndex1 = b, weight1 = 0.5f };

        static int EmitRing(List<Vector3> V, List<Vector3> Nn, List<BoneWeight> W, Transform root, Vector3 c, Quaternion r, float rx, float ry, BoneWeight bw)
        {
            int start = V.Count;
            for (int k = 0; k < RING; k++)
            {
                float a = (k / (float)RING) * Mathf.PI * 2f;
                V.Add(root.InverseTransformPoint(c + r * new Vector3(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry, 0f)));   // pos+rot only: constant bone scale cancels in the skin delta
                Nn.Add(root.InverseTransformDirection(r * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f)).normalized);
                W.Add(bw);
            }
            return start;
        }

        static int Tip(List<Vector3> V, List<Vector3> Nn, List<BoneWeight> W, Transform root, Vector3 wp, Vector3 wn, BoneWeight bw)
        {
            int idx = V.Count;
            V.Add(root.InverseTransformPoint(wp));
            Nn.Add(root.InverseTransformDirection(wn).normalized);
            W.Add(bw);
            return idx;
        }

        static void Stitch(List<int> T, int a, int c)
        {
            for (int k = 0; k < RING; k++)
            {
                int k1 = (k + 1) % RING; int a0 = a + k, a1 = a + k1, c0 = c + k, c1 = c + k1;
                T.Add(a0); T.Add(c0); T.Add(a1); T.Add(a1); T.Add(c0); T.Add(c1);
            }
        }

        static void CapFan(List<int> T, int tip, int ringStart, bool reverse)
        {
            for (int k = 0; k < RING; k++)
            {
                int k1 = (k + 1) % RING; int r0 = ringStart + k, r1 = ringStart + k1;
                if (reverse) { T.Add(tip); T.Add(r1); T.Add(r0); }
                else { T.Add(tip); T.Add(r0); T.Add(r1); }
            }
        }

        // leaf-shaped fin (tapered diamond) in the bone's x-z plane.
        static void Fin(List<Vector3> V, List<Vector3> Nn, List<int> T, List<BoneWeight> W, Transform root, Transform bt, PartGene g, BoneWeight bw)
        {
            float hx = Mathf.Max(0.12f, g.size.x) * 0.5f, hz = Mathf.Max(0.12f, g.size.z) * 0.5f;
            Vector3[] p = { new Vector3(0, 0, -hz), new Vector3(hx, 0, 0.1f * hz), new Vector3(0, 0, hz), new Vector3(-hx, 0, 0.1f * hz) };
            int b0 = V.Count; Vector3 up = bt.rotation * Vector3.up;
            foreach (var lp in p) { V.Add(root.InverseTransformPoint(bt.position + bt.rotation * lp)); Nn.Add(root.InverseTransformDirection(up).normalized); W.Add(bw); }
            T.Add(b0); T.Add(b0 + 1); T.Add(b0 + 2); T.Add(b0); T.Add(b0 + 2); T.Add(b0 + 3);   // Cull Off makes it 2-sided
        }

        // small capped ellipsoid for a branch Segment.
        static void EmitBlob(List<Vector3> V, List<Vector3> Nn, List<int> T, List<BoneWeight> W, Transform root, Transform bt, PartGene g, BoneWeight bw)
        {
            float rx = Mathf.Max(0.08f, g.size.x * 0.5f), ry = Mathf.Max(0.08f, g.size.y * 0.5f), hz = Mathf.Max(0.12f, g.size.z * 0.5f);
            int r0 = EmitRing(V, Nn, W, root, bt.position + bt.rotation * new Vector3(0, 0, -hz * 0.4f), bt.rotation, rx, ry, bw);
            int r1 = EmitRing(V, Nn, W, root, bt.position + bt.rotation * new Vector3(0, 0, hz * 0.4f), bt.rotation, rx, ry, bw);
            Stitch(T, r0, r1);
            Vector3 fwd = bt.rotation * Vector3.forward;
            int t0 = Tip(V, Nn, W, root, bt.position - fwd * hz * 1.1f, -fwd, bw);
            int t1 = Tip(V, Nn, W, root, bt.position + fwd * hz * 1.1f, fwd, bw);
            CapFan(T, t0, r0, true);
            CapFan(T, t1, r1, false);
        }

        // signed-forward axial chain of Segments from the root (Abs folded the tube); skip mirror twins.
        static List<int> AxialSpine(List<PartBuild> b)
        {
            var kids = new List<int>[b.Count];
            for (int i = 0; i < b.Count; i++) kids[i] = new List<int>();
            for (int i = 0; i < b.Count; i++) if (b[i].parentIndex >= 0) kids[b[i].parentIndex].Add(i);
            var chain = new List<int> { 0 }; var seen = new HashSet<int> { 0 }; int cur = 0;
            while (true)
            {
                int next = -1; float best = -0.1f;   // require roughly-forward (allow lateral); reject clear back-folds
                foreach (int c in kids[cur])
                {
                    if (seen.Contains(c)) continue;
                    var g = b[c].gene;
                    if (g.type != PartType.Segment) continue;
                    if (b[c].side < 0f) continue;
                    if (g.attach.z > best) { best = g.attach.z; next = c; }
                }
                if (next < 0) break;
                chain.Add(next); seen.Add(next); cur = next;
            }
            return chain;
        }
    }
}
