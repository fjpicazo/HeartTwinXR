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

            TryEdge(p0, d0, p1, d1, out Vector3? i01);
            TryEdge(p1, d1, p2, d2, out Vector3? i12);
            TryEdge(p2, d2, p0, d0, out Vector3? i20);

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
                    float best = float.PositiveInfinity;
                    Vector2 hCurr = (pts2D[curr] - pts2D[prev]).normalized;

                    for (int i = 0; i < nb.Count; i++)
                    {
                        int cand = nb[i];
                        if (cand == prev) continue;
                        Vector2 dir = (pts2D[cand] - pts2D[curr]).normalized;
                        float cost = 1f - Mathf.Clamp(Vector2.Dot(hCurr, dir), -1f, 1f); // straighter is cheaper
                        if (cost < best) { best = cost; nxt = cand; }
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
        static Vector2 Centroid(IList<Vector2> poly)
        {
            Vector2 c = Vector2.zero;
            for (int i = 0; i < poly.Count; i++) c += poly[i];
            return c / Mathf.Max(1, poly.Count);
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
            Vector2 ci = Centroid(rings[i]);
            for (int j = 0; j < nLoops; j++)
            {
                if (i == j) continue;
                if (PointInPoly(ci, rings[j])) contains[j, i] = true; // j contains i
            }
        }
        var depth = new int[nLoops];
        for (int i = 0; i < nLoops; i++)
        {
            int d = 0; for (int j = 0; j < nLoops; j++) if (contains[j, i]) d++;
            depth[i] = d;
        }
        // log some classification info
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
            if ((depth[i] % 2) != 0) continue; // not an outer
            var outer = new List<Vector2>(rings[i]);
            float aOuter = SignedArea(outer);
            if (aOuter < 0f) outer.Reverse(); // outer must be CCW

            var contourOuter = new LT.ContourVertex[outer.Count];
            for (int k = 0; k < outer.Count; k++)
                contourOuter[k].Position = new LT.Vec3(outer[k].x, outer[k].y, 0);
            tess.AddContour(contourOuter, LT.ContourOrientation.CounterClockwise);
            outerCount++;

            // holes directly inside this outer (depth+1)
            for (int h = 0; h < nLoops; h++)
            {
                if (depth[h] == depth[i] + 1 && contains[i, h])
                {
                    var hole = new List<Vector2>(rings[h]);
                    if (SignedArea(hole) > 0f) hole.Reverse(); // hole must be CW
                    var contourHole = new LT.ContourVertex[hole.Count];
                    for (int k = 0; k < hole.Count; k++)
                        contourHole[k].Position = new LT.Vec3(hole[k].x, hole[k].y, 0);
                    tess.AddContour(contourHole, LT.ContourOrientation.Clockwise);
                    holeCount++;
                }
            }
        }

        Debug.Log($"{label}: contours added -> outers={outerCount}, holes={holeCount}");

        if (outerCount == 0)
        {
            // Fallback: feed all as-is with orientation and EvenOdd rule
            Debug.LogWarning($"{label}: no OUTER loops detected; fallback to EvenOdd over all rings");
            for (int i = 0; i < nLoops; i++)
            {
                var ring = new List<Vector2>(rings[i]);
                float a = SignedArea(ring);
                var contour = new LT.ContourVertex[ring.Count];
                for (int k = 0; k < ring.Count; k++)
                    contour[k].Position = new LT.Vec3(ring[k].x, ring[k].y, 0);
                tess.AddContour(contour, a > 0f ? LT.ContourOrientation.CounterClockwise : LT.ContourOrientation.Clockwise);
            }
        }

        // First attempt: NonZero (handles nested holes robustly)
        tess.Tessellate(LT.WindingRule.NonZero, LT.ElementType.Polygons, 3);
        Debug.Log($"{label}: tess pass #1 (NonZero) -> verts={tess.Vertices?.Length ?? 0}, elements={tess.ElementCount}");

        // If still nothing, try EvenOdd
        if (tess.ElementCount == 0 || tess.Vertices == null || tess.Vertices.Length < 3)
        {
            var tessEO = new LT.Tess();
            // re-add contours (we must rebuild because Tess can't re-use after Tessellate)
            if (outerCount > 0)
            {
                for (int i = 0; i < nLoops; i++)
                {
                    if ((depth[i] % 2) != 0) continue;
                    var outer = new List<Vector2>(rings[i]);
                    if (SignedArea(outer) < 0f) outer.Reverse();
                    var c = new LT.ContourVertex[outer.Count];
                    for (int k = 0; k < outer.Count; k++) c[k].Position = new LT.Vec3(outer[k].x, outer[k].y, 0);
                    tessEO.AddContour(c, LT.ContourOrientation.CounterClockwise);
                    for (int h = 0; h < nLoops; h++)
                    {
                        if (depth[h] == depth[i] + 1 && contains[i, h])
                        {
                            var hole = new List<Vector2>(rings[h]);
                            if (SignedArea(hole) > 0f) hole.Reverse();
                            var ch = new LT.ContourVertex[hole.Count];
                            for (int k = 0; k < hole.Count; k++) ch[k].Position = new LT.Vec3(hole[k].x, hole[k].y, 0);
                            tessEO.AddContour(ch, LT.ContourOrientation.Clockwise);
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < nLoops; i++)
                {
                    var ring = new List<Vector2>(rings[i]);
                    float a = SignedArea(ring);
                    var c = new LT.ContourVertex[ring.Count];
                    for (int k = 0; k < ring.Count; k++) c[k].Position = new LT.Vec3(ring[k].x, ring[k].y, 0);
                    tessEO.AddContour(c, a > 0f ? LT.ContourOrientation.CounterClockwise : LT.ContourOrientation.Clockwise);
                }
            }

            tessEO.Tessellate(LT.WindingRule.EvenOdd, LT.ElementType.Polygons, 3);
            Debug.Log($"{label}: tess pass #2 (EvenOdd) -> verts={tessEO.Vertices?.Length ?? 0}, elements={tessEO.ElementCount}");

            if (tessEO.ElementCount == 0 || tessEO.Vertices == null || tessEO.Vertices.Length < 3)
            {
                Debug.LogWarning($"{label}: tessellation produced no elements.");
                return false;
            }
            else
            {
                // swap to EO result
                tess = tessEO;
            }
        }

        // ---------------- 7) Emit cap geometry ----------------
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

        int baseIndex = mesh.vertexCount;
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

        var outVerts = mesh.vertices.ToList(); outVerts.AddRange(capVerts);

        var outNorms = (mesh.normals != null && mesh.normals.Length == mesh.vertexCount)
            ? mesh.normals.ToList() : new List<Vector3>(mesh.vertexCount);
        while (outNorms.Count < mesh.vertexCount) outNorms.Add(Vector3.zero);
        outNorms.AddRange(capNorms);

        var outUVs = (mesh.uv != null && mesh.uv.Length == mesh.vertexCount)
            ? mesh.uv.ToList() : new List<Vector2>(mesh.vertexCount);
        while (outUVs.Count < mesh.vertexCount) outUVs.Add(Vector2.zero);
        outUVs.AddRange(capUVs);

        var outTris = mesh.triangles.ToList(); outTris.AddRange(capTris);

        mesh.Clear();
        mesh.SetVertices(outVerts);
        mesh.SetNormals(outNorms);
        mesh.SetUVs(0, outUVs);
        mesh.SetTriangles(outTris, 0);
        mesh.RecalculateBounds();

        Debug.Log($"{label}: appended cap -> capVerts={capVerts.Count}, capTris={capTris.Count/3}");
        return capTris.Count > 0;
    }

    // Plane/edge intersection helper
    static void TryEdge(Vector3 pA, float dA, Vector3 pB, float dB, out Vector3? hit)
    {
        hit = null;
        if ((dA > 0 && dB < 0) || (dA < 0 && dB > 0))
        {
            float t = dA / (dA - dB);
            hit = pA + t * (pB - pA);
        }
        else
        {
            if (Mathf.Approximately(dA, 0f) && !Mathf.Approximately(dB, 0f)) hit = pA;
            else if (Mathf.Approximately(dB, 0f) && !Mathf.Approximately(dA, 0f)) hit = pB;
        }
    }
}
