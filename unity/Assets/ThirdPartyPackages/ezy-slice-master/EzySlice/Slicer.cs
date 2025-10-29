using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using LT = LibTessDotNet; // Assumes LibTessDotNet namespace is directly accessible or aliased

namespace EzySlice
{
    public sealed class Slicer
    {
        // -----------------------------
        // Internal types & utilities
        // -----------------------------

        internal class SlicedSubmesh {
            public readonly List<Triangle> upperHull = new List<Triangle>();
            public readonly List<Triangle> lowerHull = new List<Triangle>();

            public bool hasUV {
                get {
                    if (upperHull.Count > 0) return upperHull[0].hasUV;
                    if (lowerHull.Count > 0) return lowerHull[0].hasUV;
                    return false;
                }
            }
            public bool hasNormal {
                get {
                    if (upperHull.Count > 0) return upperHull[0].hasNormal;
                    if (lowerHull.Count > 0) return lowerHull[0].hasNormal;
                    return false;
                }
            }
            public bool hasTangent {
                get {
                    if (upperHull.Count > 0) return upperHull[0].hasTangent;
                    if (lowerHull.Count > 0) return lowerHull[0].hasTangent;
                    return false;
                }
            }

            public bool isValid => upperHull.Count > 0 && lowerHull.Count > 0;
        }

        // Undirected edge key for adjacency/multiset
        private struct EdgeKey {
            public int a, b;
            public EdgeKey(int i, int j) { if (i < j) { a = i; b = j; } else { a = j; b = i; } }
            public override int GetHashCode() => (a * 73856093) ^ (b * 19349663);
            public override bool Equals(object o) {
                if (!(o is EdgeKey)) return false;
                var e = (EdgeKey)o; return a == e.a && b == e.b;
            }
        }

        // -----------------------------
        // Public entry points
        // -----------------------------

        // Slice(GameObject...) helper which resolves crossSection submesh index
        public static SlicedHull Slice(GameObject obj, Plane pl, TextureRegion crossRegion, Material crossMaterial) {
            if (!obj.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) {
                Debug.LogWarning($"EzySlice::Slice -> {obj.name} must have a valid MeshFilter Component with a mesh.");
                return null;
            }
            if (!obj.TryGetComponent<MeshRenderer>(out var renderer)) {
                Debug.LogWarning($"EzySlice::Slice -> {obj.name} must have a MeshRenderer Component.");
                return null;
            }

            Material[] materials = renderer.sharedMaterials;
            Mesh mesh = filter.sharedMesh;
            int submeshCount = mesh.subMeshCount;
            if (materials.Length != submeshCount) {
                Debug.LogWarning($"EzySlice::Slice -> {obj.name} Material array length ({materials.Length}) != submesh count ({submeshCount}). Material assignment might be incorrect.");
            }

            int crossIndex = materials.Length; // Default append
            if (crossMaterial != null) {
                for (int i = 0; i < materials.Length; i++) {
                    if (materials[i] == crossMaterial) { crossIndex = i; break; }
                }
            } else {
                crossIndex = submeshCount; // Explicitly append if no material given
            }

            return Slice(mesh, pl, crossRegion, crossIndex);
        }

        // Core slicing on a mesh
        public static SlicedHull Slice(Mesh sharedMesh, Plane pl, TextureRegion region, int crossIndex)
        {
            if (sharedMesh == null) { Debug.LogError("[EzySlice Modified] Slice Error: Input Mesh is null."); return null; }

            Vector3[] verts = sharedMesh.vertices;
            if (verts == null || verts.Length == 0) { Debug.LogWarning("[EzySlice Modified] Slice Warning: Input Mesh has no vertices."); return null; }

            Vector2[] uv = sharedMesh.uv;
            Vector3[] norm = sharedMesh.normals;
            Vector4[] tan = sharedMesh.tangents;
            int submeshCount = sharedMesh.subMeshCount;
            SlicedSubmesh[] slices = new SlicedSubmesh[submeshCount];

            // --- Capping accumulators ---
            List<Vector2> cap_pts2D = new List<Vector2>();
            // adjacency is built after parity cleanup
            Dictionary<int, List<int>> cap_adj = new Dictionary<int, List<int>>();
            Dictionary<(int, int), int> cap_q2idx = new Dictionary<(int, int), int>();
            Dictionary<EdgeKey, int> cap_edgeCounts = new Dictionary<EdgeKey, int>(512);

            Vector3? planePointLocal = null; // origin for projection

            // Adaptive weld: based on mesh size & average edge length
            var b = sharedMesh.bounds;
            float diag = b.size.magnitude;
            float avgEdge = EstimateAverageEdgeLength(sharedMesh);
            float weldEps = Mathf.Max(diag * 1e-4f, avgEdge * 1e-3f, 1e-6f);

            // Basis vectors on plane
            Vector3 n = pl.normal;
            Vector3 u, v;
            ComputeBasisVectors(n, out u, out v);

            IntersectionResult result = new IntersectionResult();
            bool genUV = uv != null && verts.Length == uv.Length;
            bool genNorm = norm != null && verts.Length == norm.Length;
            bool genTan = tan != null && verts.Length == tan.Length;

            Debug.Log($"[EzySlice Modified] Slicing Mesh '{sharedMesh.name}'. Verts={verts.Length}, Submeshes={submeshCount}. WeldEps={weldEps:E2}");

            int totalTrisProcessed = 0;
            int totalIntersections = 0;

            // -----------------------------
            // 1) Split triangles & collect intersection segments
            // -----------------------------
            for (int submesh = 0; submesh < submeshCount; submesh++)
            {
                int[] indices = sharedMesh.GetTriangles(submesh);
                int indicesCount = indices.Length;
                if (indicesCount == 0 || indicesCount % 3 != 0) {
                    slices[submesh] = new SlicedSubmesh();
                    continue;
                }

                SlicedSubmesh currentSubmeshSlice = new SlicedSubmesh();
                totalTrisProcessed += indicesCount / 3;

                for (int index = 0; index < indicesCount; index += 3)
                {
                    int i0 = indices[index + 0], i1 = indices[index + 1], i2 = indices[index + 2];
                    if (i0 >= verts.Length || i1 >= verts.Length || i2 >= verts.Length) continue;

                    Triangle newTri = new Triangle(verts[i0], verts[i1], verts[i2]);
                    if (genUV) newTri.SetUV(uv[i0], uv[i1], uv[i2]);
                    if (genNorm) newTri.SetNormal(norm[i0], norm[i1], norm[i2]);
                    if (genTan) newTri.SetTangent(tan[i0], tan[i1], tan[i2]);

                    if (newTri.Split(pl, result))
                    {
                        for (int i = 0; i < result.upperHullCount; i++) currentSubmeshSlice.upperHull.Add(result.upperHull[i]);
                        for (int i = 0; i < result.lowerHullCount; i++) currentSubmeshSlice.lowerHull.Add(result.lowerHull[i]);

                        if (result.intersectionPointCount == 2) {
                            totalIntersections++;
                            Vector3 pA3D = result.intersectionPoints[0], pB3D = result.intersectionPoints[1];
                            if (!planePointLocal.HasValue) planePointLocal = pA3D;

                            int a_idx = GetCapPointIndex(pA3D, cap_pts2D, cap_q2idx, planePointLocal.Value, u, v, n, weldEps);
                            int b_idx = GetCapPointIndex(pB3D, cap_pts2D, cap_q2idx, planePointLocal.Value, u, v, n, weldEps);

                            if (a_idx != b_idx) {
                                var ek = new EdgeKey(a_idx, b_idx);
                                cap_edgeCounts.TryGetValue(ek, out int c);
                                cap_edgeCounts[ek] = c + 1; // multiset count (will parity-reduce)
                            } else {
                                Debug.LogWarning($"[EzySlice Modified] Segment points welded to same index ({a_idx}). Skipping edge.");
                            }
                        } else if (result.intersectionPointCount != 0) {
                            Debug.LogWarning($"[EzySlice Modified] Unexpected intersection point count: {result.intersectionPointCount}");
                        }
                    } else {
                        SideOfPlane side = pl.SideOf(verts[i0]);
                        if (side == SideOfPlane.ON) side = pl.SideOf(verts[i1]);
                        if (side == SideOfPlane.ON) side = pl.SideOf(verts[i2]);

                        if (side == SideOfPlane.UP || side == SideOfPlane.ON) currentSubmeshSlice.upperHull.Add(newTri);
                        else currentSubmeshSlice.lowerHull.Add(newTri);
                    }
                }

                slices[submesh] = currentSubmeshSlice;
            }

            Debug.Log($"[EzySlice Modified] Processed {totalTrisProcessed} triangles, found {totalIntersections} intersections yielding {cap_pts2D.Count} unique points (pre-adjacency).");

            // -----------------------------
            // 2) Build adjacency from edge multiset w/ parity reduction
            // -----------------------------
            cap_adj.Clear();
            int kept = 0, removed = 0;
            foreach (var kv in cap_edgeCounts) {
                if ((kv.Value & 1) == 1) {
                    if (!cap_adj.TryGetValue(kv.Key.a, out var la)) cap_adj[kv.Key.a] = la = new List<int>(2);
                    if (!cap_adj.TryGetValue(kv.Key.b, out var lb)) cap_adj[kv.Key.b] = lb = new List<int>(2);
                    la.Add(kv.Key.b);
                    lb.Add(kv.Key.a);
                    kept++;
                } else {
                    removed++;
                }
            }
            Debug.Log($"[Capping] Edge parity cleanup: kept {kept}, removed {removed} duplicate overlaps. Nodes: {cap_adj.Count}");

            // -----------------------------
            // 3) Generate hole-aware caps (multi-island → tessellate each)
            // -----------------------------
            List<Triangle> customCapTriangles = null;
            if (cap_adj.Count >= 3 && cap_pts2D.Count >= 3 && planePointLocal.HasValue) {
                Debug.Log("[EzySlice Modified] Starting Hole-Aware Capping (multi-island)...");
                customCapTriangles = GenerateHoleAwareCap(cap_adj, cap_pts2D, planePointLocal.Value, pl.normal, u, v, region);
                if (customCapTriangles == null || customCapTriangles.Count == 0)
                    Debug.LogWarning("[EzySlice Modified] Hole-Aware Capping failed to generate triangles.");
                else
                    Debug.Log($"[EzySlice Modified] Generated {customCapTriangles.Count} cap triangles.");
            } else {
                Debug.LogWarning($"[EzySlice Modified] Not enough points/nodes or plane origin missing. Skipping capping. Points={cap_pts2D.Count}, Nodes={cap_adj.Count}, HasOrigin={planePointLocal.HasValue}");
            }

            // -----------------------------
            // 4) Build hull meshes
            // -----------------------------
            bool slicingOccurred = slices.Any(s => s != null && (s.isValid || s.upperHull.Count > 0 || s.lowerHull.Count > 0));

            if (slicingOccurred || (customCapTriangles != null && customCapTriangles.Count > 0)) {
                return CreateFrom(slices, customCapTriangles, crossIndex);
            }

            Debug.LogWarning("[EzySlice Modified] No slicing occurred and no cap generated.");
            return null;
        }

        // -----------------------------
        // Geometry helpers
        // -----------------------------

        private static void ComputeBasisVectors(Vector3 normal, out Vector3 u, out Vector3 v)
        {
            Vector3 refVector = Mathf.Abs(Vector3.Dot(normal, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
            u = Vector3.Normalize(Vector3.Cross(refVector, normal));
            v = Vector3.Cross(normal, u);
        }

        private static float EstimateAverageEdgeLength(Mesh m) {
            var v = m.vertices;
            if (v == null || v.Length < 2) return 0.001f;
            int sub = m.subMeshCount;
            long cnt = 0;
            double sum = 0;
            for (int s = 0; s < sub; s++) {
                var idx = m.GetTriangles(s);
                for (int i = 0; i + 2 < idx.Length; i += 3) {
                    var a = v[idx[i]];
                    var b = v[idx[i+1]];
                    var c = v[idx[i+2]];
                    sum += (a - b).magnitude + (b - c).magnitude + (c - a).magnitude;
                    cnt += 3;
                }
            }
            return cnt > 0 ? (float)(sum / cnt) : 0.001f;
        }

        private static int GetCapPointIndex(
            Vector3 p3D,
            List<Vector2> cap_pts2D,
            Dictionary<(int, int), int> cap_q2idx,
            Vector3 planeOrigin,
            Vector3 u,
            Vector3 v,
            Vector3 n,
            float weldEps)
        {
            Vector3 d = p3D - planeOrigin;
            Vector3 p3D_proj = p3D - Vector3.Dot(d, n) * n;
            Vector3 d_proj = p3D_proj - planeOrigin;
            var p2D = new Vector2(Vector3.Dot(d_proj, u), Vector3.Dot(d_proj, v));

            int qx = Mathf.RoundToInt(p2D.x / weldEps);
            int qy = Mathf.RoundToInt(p2D.y / weldEps);
            var key = (qx, qy);

            if (cap_q2idx.TryGetValue(key, out var existingIndex)) return existingIndex;

            int newIndex = cap_pts2D.Count;
            cap_pts2D.Add(p2D);
            cap_q2idx[key] = newIndex;
            return newIndex;
        }

        // -----------------------------
        // Cap generation (multi-island, robust loop extraction)
        // -----------------------------
        private static List<Triangle> GenerateHoleAwareCap(
            Dictionary<int, List<int>> adj,
            List<Vector2> pts2D,
            Vector3 planeOrigin,
            Vector3 planeNormal,
            Vector3 u,
            Vector3 v,
            TextureRegion region,
            float minLoopArea = 1e-5f)
        {
            Debug.Log($"[EzySlice Modified - Capping] Starting Cap Generation. Nodes: {adj.Count}, 2D Points: {pts2D.Count}");
            if (adj.Count < 3 || pts2D.Count < 3) {
                Debug.LogWarning("[EzySlice Modified - Capping] Not enough nodes or points for capping.");
                return null;
            }

            // Degree histogram for sanity
            int deg1=0, deg2=0, degOther=0;
            foreach (var kv in adj) {
                int d = kv.Value?.Count ?? 0;
                if (d == 1) deg1++;
                else if (d == 2) deg2++;
                else degOther++;
            }
            Debug.Log($"[Capping] Degree histogram: deg1={deg1}, deg2={deg2}, degOther={degOther}, nodes={adj.Count}");

            // 1) Extract closed loops by consuming edges (edge-consumer walk)
            var loops = new List<List<int>>();
            if (adj.Count < 2) { Debug.LogWarning("Adjacency too small."); return null; }

            // Copy adjacency into mutable stacks
            var adjWork = new Dictionary<int, Stack<int>>(adj.Count);
            foreach (var kv in adj) {
                var st = new Stack<int>(kv.Value.Count);
                foreach (var nbor in kv.Value) st.Push(nbor);
                adjWork[kv.Key] = st;
            }

            var used = new HashSet<EdgeKey>(adj.Count * 2);

            foreach (var start in adjWork.Keys.ToList()) {
                var st = adjWork[start];
                if (st.Count == 0) continue;

                while (st.Count > 0) {
                    int curr = start;
                    var ring = new List<int>(32);
                    ring.Add(curr);

                    int guard = 0;
                    while (guard++ < adj.Count * 4) {
                        if (!adjWork.TryGetValue(curr, out var s) || s.Count == 0) break;

                        int nxt = -1;
                        // Pop until we find an unused edge
                        while (s.Count > 0) {
                            int cand = s.Pop();
                            var ek = new EdgeKey(curr, cand);
                            if (!used.Contains(ek)) {
                                used.Add(ek);
                                nxt = cand;
                                break;
                            }
                        }
                        if (nxt == -1) break; // dead end

                        // Remove reverse direction from 'nxt' stack (one instance)
                        if (adjWork.TryGetValue(nxt, out var back)) {
                            if (back.Count > 0) {
                                var tmp = new Stack<int>(back.Count);
                                bool removedOne = false;
                                while (back.Count > 0) {
                                    int pop = back.Pop();
                                    if (!removedOne && pop == curr) { removedOne = true; continue; }
                                    tmp.Push(pop);
                                }
                                var restore = new Stack<int>(tmp.Count);
                                while (tmp.Count > 0) restore.Push(tmp.Pop());
                                adjWork[nxt] = restore;
                            }
                        }

                        curr = nxt;
                        ring.Add(curr);

                        if (curr == start) break; // closed
                    }

                    if (ring.Count >= 4 && ring[0] == ring[ring.Count - 1]) {
                        ring.RemoveAt(ring.Count - 1); // remove duplicate closing vertex
                        bool ok = true;
                        for (int i = 0; i < ring.Count; i++) {
                            int a = ring[i], b2 = ring[(i + 1) % ring.Count];
                            if (a == b2 || a < 0 || a >= pts2D.Count || b2 < 0 || b2 >= pts2D.Count) { ok = false; break; }
                        }
                        if (ok) loops.Add(ring);
                    }
                }
            }

            Debug.Log($"[Capping] Edge-consumer loop extraction found {loops.Count} loops.");
            if (loops.Count == 0) { Debug.LogWarning("No loops were successfully stitched."); return null; }

            // 2) Clean rings: remove collinear, tiny area
            var rings = new List<List<Vector2>>();
            var ringAreas = new List<float>();
            int loopIndex = 0;
            foreach (var loopIndices in loops) {
                var ring2D = new List<Vector2>(loopIndices.Count);
                bool missingPoint = false;
                foreach (int index in loopIndices) {
                    if (index >= 0 && index < pts2D.Count) ring2D.Add(pts2D[index]);
                    else { Debug.LogError($"Ring Cleaning Error: Invalid index {index}!"); missingPoint = true; break; }
                }
                if (missingPoint || ring2D.Count < 3) { loopIndex++; continue; }

                ring2D = RemoveCollinear(ring2D, 1e-14f);
                if (ring2D.Count < 3) { Debug.LogWarning($"Loop {loopIndex} too small after collinear removal."); loopIndex++; continue; }

                float area = SignedArea(ring2D);
                if (Mathf.Abs(area) < minLoopArea) { Debug.LogWarning($"Loop {loopIndex} area {area} below minimum."); loopIndex++; continue; }

                rings.Add(ring2D);
                ringAreas.Add(area);
                loopIndex++;
            }

            Debug.Log($"[EzySlice Modified - Capping] Cleaned/Simplified to {rings.Count} valid loops (min area: {minLoopArea}).");
            if (rings.Count == 0) return null;

            // 3) Build containment: for each loop, find its IMMEDIATE parent (smallest area container)
            int L = rings.Count;
            int[] parent = new int[L]; for (int i = 0; i < L; i++) parent[i] = -1;

            // representative point for each loop (use vertex 0)
            Vector2[] rep = new Vector2[L];
            for (int i = 0; i < L; i++) rep[i] = rings[i][0];

            for (int i = 0; i < L; i++) {
                float ai = Mathf.Abs(ringAreas[i]);
                int bestParent = -1;
                float bestArea = float.PositiveInfinity;
                for (int j = 0; j < L; j++) {
                    if (i == j) continue;
                    float aj = Mathf.Abs(ringAreas[j]);
                    if (aj <= ai) continue; // parent must be strictly larger
                    if (PointInPolygon(rep[i], rings[j])) {
                        if (aj < bestArea) { bestArea = aj; bestParent = j; }
                    }
                }
                parent[i] = bestParent; // -1 if none -> outer loop
            }

            // 4) For each outer loop, collect its immediate children as holes, tessellate island
            var allCapTris = new List<Triangle>(L * 8);
            for (int outer = 0; outer < L; outer++) {
                if (parent[outer] != -1) continue; // not an outer

                // Build island contours: outer + its direct children
                var contours = new List<(int idx, bool isOuter)>();
                contours.Add((outer, true));
                for (int k = 0; k < L; k++) {
                    if (parent[k] == outer) contours.Add((k, false));
                }

                if (contours.Count == 0) continue;

                var tess = new LT.Tess { NoEmptyPolygons = true };
                int added = 0;
                for (int ci = 0; ci < contours.Count; ci++) {
                    int idx = contours[ci].idx;
                    bool isOuter = contours[ci].isOuter;
                    var ring = rings[idx];

                    // Skip degenerate consecutive duplicates
                    bool hasDup = false;
                    for (int k = 0; k < ring.Count; k++) {
                        if ((ring[k] - ring[(k + 1) % ring.Count]).sqrMagnitude < 1e-12f) { hasDup = true; break; }
                    }
                    if (hasDup) { Debug.LogWarning($"Island {outer}: skipping loop {idx} due to dup verts"); continue; }

                    var contourVertices = new LT.ContourVertex[ring.Count];
                    for (int k = 0; k < ring.Count; k++) {
                        contourVertices[k].Position = new LT.Vec3(ring[k].x, ring[k].y, 0);
                    }

                    // Enforce LibTess orientation rules
                    bool isCurrentlyCCW = ringAreas[idx] > 0;
                    if (isOuter && !isCurrentlyCCW) {
                        System.Array.Reverse(contourVertices);
                    } else if (!isOuter && isCurrentlyCCW) {
                        System.Array.Reverse(contourVertices);
                    }

                    try { tess.AddContour(contourVertices); added++; }
                    catch (System.Exception e) { Debug.LogError($"AddContour FAILED (loop {idx}): {e.Message}"); }
                }

                if (added == 0) continue;

                try { tess.Tessellate(LT.WindingRule.NonZero, LT.ElementType.Polygons, 3); }
                catch (System.Exception e) { Debug.LogError($"Tessellate FAILED (island {outer}): {e.Message}"); continue; }

                if (tess.ElementCount == 0 || tess.Vertices == null || tess.Vertices.Length < 3) continue;

                // Emit this island's cap triangles in 3D and append
                var tessVerts = tess.Vertices;
                var tessElems = tess.Elements;
                Vector3 capN = planeNormal;
                Vector4 tangent = new Vector4(u.x, u.y, u.z, 1.0f);

                for (int e = 0; e < tess.ElementCount; e++) {
                    int baseIdx = e * 3;
                    int i0_tess = tessElems[baseIdx + 0];
                    int i1_tess = tessElems[baseIdx + 1];
                    int i2_tess = tessElems[baseIdx + 2];

                    if (i0_tess < 0 || i0_tess >= tessVerts.Length ||
                        i1_tess < 0 || i1_tess >= tessVerts.Length ||
                        i2_tess < 0 || i2_tess >= tessVerts.Length) {
                        Debug.LogError($"Tess index OOB ({i0_tess},{i1_tess},{i2_tess}) len {tessVerts.Length}");
                        continue;
                    }

                    Vector2 pA2D = new Vector2(tessVerts[i0_tess].Position.X, tessVerts[i0_tess].Position.Y);
                    Vector2 pB2D = new Vector2(tessVerts[i1_tess].Position.X, tessVerts[i1_tess].Position.Y);
                    Vector2 pC2D = new Vector2(tessVerts[i2_tess].Position.X, tessVerts[i2_tess].Position.Y);

                    // enforce CCW area in 2D
                    float triArea2D = (pB2D.x - pA2D.x) * (pC2D.y - pA2D.y) - (pB2D.y - pA2D.y) * (pC2D.x - pA2D.x);
                    if (triArea2D < 0) { var tmp = pB2D; pB2D = pC2D; pC2D = tmp; }

                    Vector3 pA3D = planeOrigin + u * pA2D.x + v * pA2D.y;
                    Vector3 pB3D = planeOrigin + u * pB2D.x + v * pB2D.y;
                    Vector3 pC3D = planeOrigin + u * pC2D.x + v * pC2D.y;

                    Triangle tri = new Triangle(pA3D, pB3D, pC3D);
                    tri.SetUV(region.Map(pA2D), region.Map(pB2D), region.Map(pC2D));
                    tri.SetNormal(capN, capN, capN);
                    tri.SetTangent(tangent, tangent, tangent);
                    allCapTris.Add(tri);
                }
            }

            Debug.Log($"Generated {allCapTris.Count} cap triangles across all islands.");
            return allCapTris;
        }

        // -----------------------------
        // Simple geometry helpers
        // -----------------------------

        private static float SignedArea(IList<Vector2> poly) {
            double A = 0;
            if (poly == null || poly.Count < 3) return 0;
            for (int i = 0; i < poly.Count; i++) {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                A += (double)p.x * q.y - (double)q.x * p.y;
            }
            return (float)(0.5 * A);
        }

        private static List<Vector2> RemoveCollinear(List<Vector2> pts, float toleranceSq = 1e-14f) {
            if (pts == null || pts.Count < 3) return pts;
            List<Vector2> output = new List<Vector2>(pts.Count);
            if (pts.Count == 0) return output;
            output.Add(pts[0]);
            for (int i = 1; i < pts.Count; i++) {
                if (output.Count < 1) { output.Add(pts[i]); continue; }
                Vector2 prev = output[output.Count - 1];
                Vector2 curr = pts[i];
                Vector2 next = pts[(i + 1) % pts.Count];
                if ((curr - prev).sqrMagnitude < toleranceSq) { continue; }
                Vector2 prevToCurr = curr - prev;
                Vector2 currToNext = next - curr;
                if (prevToCurr.sqrMagnitude > toleranceSq && currToNext.sqrMagnitude > toleranceSq) {
                    float crossMagSq = Mathf.Pow(prevToCurr.x * currToNext.y - prevToCurr.y * currToNext.x, 2);
                    if (crossMagSq / (prevToCurr.sqrMagnitude * currToNext.sqrMagnitude) > toleranceSq) { output.Add(curr); }
                } else { output.Add(curr); }
            }
            if (output.Count >= 3) {
                Vector2 secondLast = output[output.Count - 2];
                Vector2 last = output[output.Count - 1];
                Vector2 first = output[0];
                Vector2 secondLastToLast = last - secondLast;
                Vector2 lastToFirst = first - last;
                if (secondLastToLast.sqrMagnitude > toleranceSq && lastToFirst.sqrMagnitude > toleranceSq) {
                    float crossMagSq = Mathf.Pow(secondLastToLast.x * lastToFirst.y - secondLastToLast.y * lastToFirst.x, 2);
                    if (crossMagSq / (secondLastToLast.sqrMagnitude * lastToFirst.sqrMagnitude) < toleranceSq) { output.RemoveAt(output.Count - 1); }
                }
            }
            if (output.Count >= 2 && (output[0] - output[output.Count - 1]).sqrMagnitude < 1e-12f) { output.RemoveAt(output.Count - 1); }
            return output.Count >= 3 ? output : pts;
        }

        private static bool PointInPolygon(Vector2 p, List<Vector2> poly) {
            // standard ray-cast (odd-even)
            bool inside = false;
            int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++) {
                Vector2 pi = poly[i], pj = poly[j];
                bool intersect = ((pi.y > p.y) != (pj.y > p.y)) &&
                                 (p.x < (pj.x - pi.x) * (p.y - pi.y) / (pj.y - pi.y + 1e-20f) + pi.x);
                if (intersect) inside = !inside;
            }
            return inside;
        }

        // -----------------------------
        // Mesh building
        // -----------------------------

        private static SlicedHull CreateFrom(SlicedSubmesh[] meshes, List<Triangle> customCapTriangles, int crossSectionIndex) {
            int submeshCount = meshes.Length;
            int upperHullCount = 0, lowerHullCount = 0;
            for (int submesh = 0; submesh < submeshCount; submesh++) {
                if (meshes[submesh] == null) continue;
                upperHullCount += meshes[submesh].upperHull.Count;
                lowerHullCount += meshes[submesh].lowerHull.Count;
            }
            Mesh upperHull = CreateUpperHull(meshes, upperHullCount, customCapTriangles, crossSectionIndex);
            Mesh lowerHull = CreateLowerHull(meshes, lowerHullCount, customCapTriangles, crossSectionIndex);
            return new SlicedHull(upperHull, lowerHull);
        }

        private static Mesh CreateUpperHull(SlicedSubmesh[] mesh, int total, List<Triangle> customCap, int crossSectionIndex) {
            return CreateHull(mesh, total, customCap, crossSectionIndex, true);
        }
        private static Mesh CreateLowerHull(SlicedSubmesh[] mesh, int total, List<Triangle> customCap, int crossSectionIndex) {
            return CreateHull(mesh, total, customCap, crossSectionIndex, false);
        }

        // Replace your existing CreateHull with this version.
        // It preserves all original submeshes and appends caps into crossIndex.

        private static Mesh CreateHull(
            SlicedSubmesh[] meshes,
            int totalOriginalTris,
            System.Collections.Generic.List<Triangle> customCap,
            int crossIndex,
            bool isUpper)
        {
            int originalSubmeshCount = meshes.Length;
            int capTriCount = customCap != null ? customCap.Count : 0;

            if (totalOriginalTris <= 0 && capTriCount <= 0) {
                Debug.LogWarning($"[CreateHull {(isUpper ? "Upper" : "Lower")}] No geometry. Returning null.");
                return null;
            }

            var newMesh = new Mesh();
            if ((totalOriginalTris + capTriCount) * 3 > 65535)
                newMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            // Decide attributes by inspecting contributors and cap
            bool hasUV = capTriCount > 0, hasNormal = capTriCount > 0, hasTangent = capTriCount > 0;
            for (int i = 0; i < meshes.Length && (!hasUV || !hasNormal || !hasTangent); ++i) {
                var m = meshes[i];
                if (m == null) continue;
                var hull = isUpper ? m.upperHull : m.lowerHull;
                if (hull.Count == 0) continue;
                if (!hasUV) hasUV = m.hasUV;
                if (!hasNormal) hasNormal = m.hasNormal;
                if (!hasTangent) hasTangent = m.hasTangent;
            }

            var vertices = new System.Collections.Generic.List<Vector3>((totalOriginalTris + capTriCount) * 3);
            System.Collections.Generic.List<Vector2> uvs = hasUV ? new System.Collections.Generic.List<Vector2>((totalOriginalTris + capTriCount) * 3) : null;
            System.Collections.Generic.List<Vector3> normals = hasNormal ? new System.Collections.Generic.List<Vector3>((totalOriginalTris + capTriCount) * 3) : null;
            System.Collections.Generic.List<Vector4> tangents = hasTangent ? new System.Collections.Generic.List<Vector4>((totalOriginalTris + capTriCount) * 3) : null;

            // One index list per output submesh (preserve originals, plus room for cap index)
            int outSubmeshCount = Mathf.Max(originalSubmeshCount, crossIndex + 1);
            var submeshIndices = new System.Collections.Generic.List<int>[outSubmeshCount];
            for (int s = 0; s < outSubmeshCount; s++)
                submeshIndices[s] = new System.Collections.Generic.List<int>(1024);

            // 1) Add original triangles into their original submesh slot
            for (int s = 0; s < originalSubmeshCount; s++) {
                var part = meshes[s];
                if (part == null) continue;
                var hull = isUpper ? part.upperHull : part.lowerHull;
                if (hull.Count == 0) continue;

                foreach (var tri in hull) {
                    int i0 = vertices.Count;
                    int i1 = i0 + 1;
                    int i2 = i0 + 2;

                    vertices.Add(tri.positionA);
                    vertices.Add(tri.positionB);
                    vertices.Add(tri.positionC);

                    if (uvs != null) {
                        uvs.Add(tri.hasUV ? tri.uvA : Vector2.zero);
                        uvs.Add(tri.hasUV ? tri.uvB : Vector2.zero);
                        uvs.Add(tri.hasUV ? tri.uvC : Vector2.zero);
                    }
                    if (normals != null) {
                        normals.Add(tri.hasNormal ? tri.normalA : Vector3.up);
                        normals.Add(tri.hasNormal ? tri.normalB : Vector3.up);
                        normals.Add(tri.hasNormal ? tri.normalC : Vector3.up);
                    }
                    if (tangents != null) {
                        tangents.Add(tri.hasTangent ? tri.tangentA : new Vector4(1,0,0,1));
                        tangents.Add(tri.hasTangent ? tri.tangentB : new Vector4(1,0,0,1));
                        tangents.Add(tri.hasTangent ? tri.tangentC : new Vector4(1,0,0,1));
                    }

                    // Keep in SAME submesh 's'
                    submeshIndices[s].Add(i0);
                    submeshIndices[s].Add(i1);
                    submeshIndices[s].Add(i2);
                }
            }

            // 2) Append cap triangles into crossIndex submesh
            if (customCap != null && capTriCount > 0) {
                var dst = submeshIndices[crossIndex];

                foreach (var tri in customCap) {
                    int i0 = vertices.Count;
                    int i1 = i0 + 1;
                    int i2 = i0 + 2;

                    vertices.Add(tri.positionA);
                    vertices.Add(tri.positionB);
                    vertices.Add(tri.positionC);

                    if (uvs != null) {
                        uvs.Add(tri.uvA);
                        uvs.Add(tri.uvB);
                        uvs.Add(tri.uvC);
                    }

                    // Flip normals for the "upper" half so both halves face outward
                    Vector3 nA = isUpper ? -tri.normalA : tri.normalA;
                    Vector3 nB = isUpper ? -tri.normalB : tri.normalB;
                    Vector3 nC = isUpper ? -tri.normalC : tri.normalC;
                    if (normals != null) {
                        normals.Add(nA); normals.Add(nB); normals.Add(nC);
                    }
                    if (tangents != null) {
                        tangents.Add(tri.tangentA); tangents.Add(tri.tangentB); tangents.Add(tri.tangentC);
                    }

                    // Winding so the visible face points outward:
                    // - UPPER: reverse order
                    // - LOWER: keep order
                    if (isUpper) {
                        dst.Add(i0); dst.Add(i2); dst.Add(i1);
                    } else {
                        dst.Add(i0); dst.Add(i1); dst.Add(i2);
                    }
                }
            }

            // 3) Finalize buffers
            newMesh.SetVertices(vertices);
            if (uvs != null && uvs.Count == vertices.Count) newMesh.SetUVs(0, uvs);
            if (normals != null && normals.Count == vertices.Count) newMesh.SetNormals(normals);
            if (tangents != null && tangents.Count == vertices.Count) newMesh.SetTangents(tangents);

            // Count total tris to guard against empty
            int totalTri = 0;
            for (int s = 0; s < outSubmeshCount; s++) totalTri += submeshIndices[s].Count;
            if (totalTri == 0) { Debug.LogError("[CreateHull] Mesh has NO triangles!"); return null; }

            newMesh.subMeshCount = outSubmeshCount;
            for (int s = 0; s < outSubmeshCount; s++)
                newMesh.SetTriangles(submeshIndices[s], s, false);

            newMesh.RecalculateBounds();
            // (Normals/Tangents were set explicitly — no need to recalc)

            Debug.Log($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Finalized. Verts={newMesh.vertexCount}, Submeshes={newMesh.subMeshCount}, CapInSubmesh={crossIndex}");
            return newMesh;
        }

    }
}
