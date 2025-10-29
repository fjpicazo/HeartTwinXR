using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LT = LibTessDotNet;

public static class HoleAwareCapper
{
    /// <summary>
    /// Fast, hole-aware cap: intersect triangles with plane, stitch section loops in 2D,
    /// group outer + immediate holes, tessellate (outer minus holes).
    /// Returns true if any cap triangles were appended.
    ///
    /// Set label to "Top"/"Bottom" (or anything) to identify logs.
    /// </summary>
    public static bool AddCapFromPlaneSection(
        Mesh mesh,
        Vector3 planePointLocal,
        Vector3 planeNormalLocal,
        Material capMaterial, // <-- FIX: Added cap material parameter
        bool flipNormal = false,
        float weldEps = 5e-4f,
        float tolOnPlane = 2e-4f,
        float minLoopArea = 1e-5f,
        string label = "Cap")
    {
        if (mesh == null || mesh.vertexCount == 0)
        {
            Debug.LogWarning($"{label}: mesh null/empty");
            return false;
        }

        // ---------------- Basis ----------------
        Vector3 n = planeNormalLocal.normalized;
        Vector3 up = Mathf.Abs(Vector3.Dot(n, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
        Vector3 u = Vector3.Normalize(Vector3.Cross(up, n));
        Vector3 v = Vector3.Cross(n, u);
        
        if (Vector3.Dot(Vector3.Cross(u,v), n) < 0) {
            v = -v; // Ensure right-handed basis
        }

        var verts = mesh.vertices;
        var tris  = mesh.triangles;
        if (verts == null || verts.Length == 0 || tris == null || tris.Length == 0)
        {
            Debug.LogWarning($"{label}: no verts/tris");
            return false;
        }

        // ---------------- 1) Intersect with plane ----------------
        int triCount = tris.Length / 3;
        var segments = new List<(Vector3 a, Vector3 b)>(triCount / 2 + 8);

        int coplanarSkip = 0;
        for (int t = 0; t < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
            Vector3 p0 = verts[i0], p1 = verts[i1], p2 = verts[i2];

            float d0 = Vector3.Dot(p0 - planePointLocal, n);
            float d1 = Vector3.Dot(p1 - planePointLocal, n);
            float d2 = Vector3.Dot(p2 - planePointLocal, n);

            bool c0 = Mathf.Abs(d0) <= tolOnPlane;
            bool c1 = Mathf.Abs(d1) <= tolOnPlane;
            bool c2 = Mathf.Abs(d2) <= tolOnPlane;

            if (c0 && c1 && c2) { coplanarSkip++; continue; }

            TryEdge(p0, d0, p1, d1, tolOnPlane, out Vector3? i01);
            TryEdge(p1, d1, p2, d2, tolOnPlane, out Vector3? i12);
            TryEdge(p2, d2, p0, d0, tolOnPlane, out Vector3? i20);

            int hits = 0; Vector3 A = default, B = default;
            if (i01.HasValue) { if (hits == 0) A = i01.Value; else B = i01.Value; hits++; }
            if (i12.HasValue) { if (hits == 0) A = i12.Value; else B = i12.Value; hits++; }
            if (i20.HasValue) { if (hits == 0) A = i20.Value; else B = i20.Value; hits++; }

            if (hits == 2) segments.Add((A, B));
        }
        Debug.Log($"{label}: tris={triCount}, coplanarSkipped={coplanarSkip}, segments={segments.Count}");
        if (segments.Count == 0) { Debug.LogWarning($"{label}: no section segments -> no cap"); return false; }

        // ---------------- 2) Weld endpoints & build adjacency ----------------
        var q2idx = new Dictionary<(int,int), int>(segments.Count * 2);
        var pts2D = new List<Vector2>(segments.Count * 2);

        int QuantizeAdd(Vector3 p)
        {
            Vector3 d = p - planePointLocal;
            var q2 = new Vector2(Vector3.Dot(d, u), Vector3.Dot(d, v));
            int qx = Mathf.RoundToInt(q2.x / weldEps);
            int qy = Mathf.RoundToInt(q2.y / weldEps);
            var key = (qx, qy);
            if (q2idx.TryGetValue(key, out int id)) return id;
            id = pts2D.Count; q2idx[key] = id; pts2D.Add(q2);
            return id;
        }

        var adj = new Dictionary<int, List<int>>(pts2D.Capacity);
        void AddEdge(int a, int b)
        {
            if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<int>(2);
            if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<int>(2);
            la.Add(b); lb.Add(a);
        }
        foreach (var (a3, b3) in segments)
        {
            int a = QuantizeAdd(a3);
            int b = QuantizeAdd(b3);
            if (a != b) AddEdge(a, b);
        }
        Debug.Log($"{label}: weldedPts2D={pts2D.Count}, graphNodes={adj.Count}");

        // ---------------- 3) Stitch closed loops (direction-aware) ----------------
        //    FIX: Replaced "straightest path" logic with robust "angular sweep" logic.
        //    This new stitcher always picks the "left-most" turn, which correctly
        //    traces complex boundaries and separates inner holes from outer loops.
        // --------------------------------------------------------------------------
        var used = new HashSet<(int,int)>();
        var loops = new List<List<int>>();

        foreach (var kv in adj)
        {
            int start = kv.Key;
            if (!adj.TryGetValue(start, out var nbStart) || nbStart.Count == 0) continue;

            foreach (int firstNext in nbStart)
            {
                if (used.Contains((start, firstNext))) continue;

                var loop = new List<int>(64);
                int prev = start, curr = firstNext;
                loop.Add(prev);

                for (int guard = 0; guard < 200000; guard++)
                {
                    loop.Add(curr);
                    used.Add((prev, curr));
                    used.Add((curr, prev));

                    if (!adj.TryGetValue(curr, out var nb) || nb.Count == 0) break;

                    int nxt = -1;
                    float bestAngle = -Mathf.Infinity; // We want the most "left" turn (largest angle)
                    Vector2 hCurr = (pts2D[curr] - pts2D[prev]).normalized;
                    Vector2 hCurrPerp = new Vector2(-hCurr.y, hCurr.x); // 90-deg left perpendicular

                    for (int i = 0; i < nb.Count; i++)
                    {
                        int cand = nb[i];
                        if (cand == prev) continue;
                        Vector2 dir = (pts2D[cand] - pts2D[curr]).normalized;

                        float dotFwd = Vector2.Dot(hCurr, dir);
                        float dotLeft = Vector2.Dot(hCurrPerp, dir);

                        // Angle from -PI (fully right) to +PI (fully left)
                        float angle = Mathf.Atan2(dotLeft, dotFwd);

                        if (angle > bestAngle)
                        {
                            bestAngle = angle;
                            nxt = cand;
                        }
                    }

                    if (nxt == -1) break;
                    if (nxt == start) { loop.Add(start); break; }
                    prev = curr; curr = nxt;
                }

                if (loop.Count >= 3 && loop[0] == loop[^1]) loop.RemoveAt(loop.Count - 1);
                if (loop.Count >= 3) loops.Add(loop);
            }
        }
        Debug.Log($"{label}: rawLoops={loops.Count}");
        if (loops.Count == 0) { Debug.LogWarning($"{label}: no stitched loops -> no cap"); return false; }

        // Helpers
        static float SignedArea(IList<Vector2> poly)
        {
            double A = 0;
            for (int i = 0; i < poly.Count; i++) { var p = poly[i]; var q = poly[(i + 1) % poly.Count]; A += (double)p.x * q.y - (double)q.x * p.y; }
            return (float)(0.5 * A);
        }
        static List<Vector2> OrderedWeld2D(List<Vector2> pts, float eps)
        {
            var outPts = new List<Vector2>(pts.Count);
            if (pts.Count == 0) return outPts;
            float e2 = eps * eps;
            Vector2 prev = pts[0]; outPts.Add(prev);
            for (int i = 1; i < pts.Count; i++) if ((pts[i] - prev).sqrMagnitude > e2) { outPts.Add(pts[i]); prev = pts[i]; }
            if (outPts.Count >= 3 && (outPts[0] - outPts[^1]).sqrMagnitude <= e2) outPts.RemoveAt(outPts.Count - 1);
            return outPts;
        }
        static List<Vector2> RemoveColinear(List<Vector2> pts, float eps)
        {
            if (pts.Count < 3) return pts;
            var outPts = new List<Vector2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[(i - 1 + pts.Count) % pts.Count]; var b = pts[i]; var c = pts[(i + 1) % pts.Count];
                var ab = (b - a); var bc = (c - b);
                float cross = ab.x * bc.y - ab.y * bc.x;
                if (Mathf.Abs(cross) > eps) outPts.Add(b);
            }
            return outPts.Count >= 3 ? outPts : pts;
        }
        static bool PointInPoly(Vector2 p, IList<Vector2> poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var pi = poly[i]; var pj = poly[j];
                bool inter = ((pi.y > p.y) != (pj.y > p.y)) &&
                             (p.x < (pj.x - pi.x) * (p.y - pi.y) / (pj.y - pi.y + 1e-20f) + pi.x);
                if (inter) inside = !inside;
            }
            return inside;
        }

        // ---------------- 4) Clean rings ----------------
        var rings = new List<List<Vector2>>(loops.Count);
        int tinyDrop = 0;
        for (int L = 0; L < loops.Count; L++)
        {
            var loop = loops[L];
            var ring2 = new List<Vector2>(loop.Count);
            for (int k = 0; k < loop.Count; k++) ring2.Add(pts2D[loop[k]]);
            ring2 = OrderedWeld2D(ring2, weldEps);
            ring2 = RemoveColinear(ring2, 1e-8f);
            if (ring2.Count < 3) { tinyDrop++; continue; }
            float a = SignedArea(ring2);
            if (Mathf.Abs(a) < minLoopArea) { tinyDrop++; continue; }
            rings.Add(ring2);
        }
        Debug.Log($"{label}: rings={rings.Count}, tinyDropped={tinyDrop}");
        if (rings.Count == 0) { Debug.LogWarning($"{label}: no valid rings -> no cap"); return false; }

        // ---------------- 5) Containment (depths) ----------------
        int nLoops = rings.Count;
        var contains = new bool[nLoops, nLoops];
        for (int i = 0; i < nLoops; i++)
        {
            if (rings[i] == null || rings[i].Count == 0) continue;
            Vector2 testP = rings[i][0];
            for (int j = 0; j < nLoops; j++)
            {
                if (i == j) continue;
                if (PointInPoly(testP, rings[j])) contains[j, i] = true; // j contains i
            }
        }
        var depth = new int[nLoops];
        for (int i = 0; i < nLoops; i++)
        {
            int d = 0; for (int j = 0; j < nLoops; j++) if (contains[j, i]) d++;
            depth[i] = d;
        }
        for (int i = 0; i < nLoops; i++)
        {
            float a = SignedArea(rings[i]);
            Debug.Log($"{label}: loop[{i}] depth={depth[i]} area={a} orient={(a>0f?"CCW":"CW")}");
        }

        // ---------------- 6) Build tess contours (outer+holes) ----------------
        int outerCount = 0, holeCount = 0;
        var tess = new LT.Tess();

        for (int i = 0; i < nLoops; i++)
        {
            var ring = rings[i];
            var contourVertices = new LT.ContourVertex[ring.Count];
            for (int k = 0; k < ring.Count; k++)
                contourVertices[k].Position = new LT.Vec3(ring[k].x, ring[k].y, 0);

            if (depth[i] % 2 == 0) // Even depth (0, 2, ..) = Solid
            {
                tess.AddContour(contourVertices, LT.ContourOrientation.CounterClockwise);
                outerCount++;
            }
            else // Odd depth (1, 3, ..) = Hole
            {
                tess.AddContour(contourVertices, LT.ContourOrientation.Clockwise);
                holeCount++;
            }
        }
        Debug.Log($"{label}: contours added -> outers={outerCount}, holes={holeCount}");

        if (outerCount == 0)
        {
             Debug.LogWarning($"{label}: No outer contours found. Cannot tessellate.");
             return false;
        }

        tess.Tessellate(LT.WindingRule.NonZero, LT.ElementType.Polygons, 3);
        Debug.Log($"{label}: tess pass -> verts={tess.Vertices?.Length ?? 0}, elements={tess.ElementCount}");

        if (tess.ElementCount == 0 || tess.Vertices == null || tess.Vertices.Length < 3)
        {
            Debug.LogWarning($"{label}: tessellation produced no elements.");
            return false;
        }

        // ---------------- 7) Emit cap geometry ----------------
        //    FIX: This section is modified to add the cap as a NEW submesh
        //    instead of adding it to submesh 0.
        // ----------------------------------------------------------------
        var capVerts = new List<Vector3>(tess.Vertices.Length);
        var capNorms = new List<Vector3>(tess.Vertices.Length);
        var capUVs   = new List<Vector2>(tess.Vertices.Length);

        Vector3 capN = flipNormal ? -n : n;
        for (int i = 0; i < tess.Vertices.Length; i++)
        {
            var p = tess.Vertices[i].Position;
            Vector3 lp = planePointLocal + u * p.X + v * p.Y;
            capVerts.Add(lp);
            capNorms.Add(capN);
            capUVs.Add(new Vector2(p.X, p.Y));
        }

        // Get original mesh data BEFORE clearing
        var outVerts = mesh.vertices.ToList();
        var outNorms = (mesh.normals != null && mesh.normals.Length == mesh.vertexCount)
            ? mesh.normals.ToList() : new List<Vector3>(mesh.vertexCount);
        while (outNorms.Count < mesh.vertexCount) outNorms.Add(Vector3.zero);
        
        var outUVs = (mesh.uv != null && mesh.uv.Length == mesh.vertexCount)
            ? mesh.uv.ToList() : new List<Vector2>(mesh.vertexCount);
        while (outUVs.Count < mesh.vertexCount) outUVs.Add(Vector2.zero);

        var originalTris = mesh.GetTriangles(0).ToList();

        //--- Add new cap data ---
        int baseIndex = outVerts.Count; // Cap verts start *after* existing verts
        outVerts.AddRange(capVerts);
        outNorms.AddRange(capNorms);
        outUVs.AddRange(capUVs);
        
        var capTris = new List<int>(tess.ElementCount * 3);
        for (int e = 0; e < tess.ElementCount; e++)
        {
            int ia = tess.Elements[e * 3 + 0];
            int ib = tess.Elements[e * 3 + 1];
            int ic = tess.Elements[e * 3 + 2];
            if (flipNormal) (ib, ic) = (ic, ib);
            capTris.Add(baseIndex + ia);
            capTris.Add(baseIndex + ib);
            capTris.Add(baseIndex + ic);
        }

        //--- Rebuild mesh with 2 submeshes ---
        mesh.Clear();
        mesh.SetVertices(outVerts);
        mesh.SetNormals(outNorms);
        mesh.SetUVs(0, outUVs);

        mesh.subMeshCount = 2;
        mesh.SetTriangles(originalTris, 0); // Original mesh part
        mesh.SetTriangles(capTris, 1);      // New cap part

        mesh.RecalculateBounds();

        Debug.Log($"{label}: appended cap -> capVerts={capVerts.Count}, capTris={capTris.Count/3}");
        return capTris.Count > 0;
    }

    // Plane/edge intersection helper
    static void TryEdge(Vector3 pA, float dA, Vector3 pB, float dB, float tol, out Vector3? hit)
    {
        hit = null;
        bool cA = Mathf.Abs(dA) <= tol;
        bool cB = Mathf.Abs(dB) <= tol;

        if (cA && cB) return; // Both on plane, not a crossing

        if ((dA > 0 && dB < 0) || (dA < 0 && dB > 0))
        {
            float t = dA / (dA - dB);
            hit = pA + t * (pB - pA);
        }
        else if (cA)
        {
             hit = pA;
        }
        else if (cB)
        {
             hit = pB;
        }
    }
}