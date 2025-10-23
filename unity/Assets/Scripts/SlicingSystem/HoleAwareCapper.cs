using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using LT = LibTessDotNet;

public static class HoleAwareCapper
{
    /// <summary>
    /// Robust cap: compute section loops by intersecting the mesh with the plane, then tessellate (holes preserved).
    /// Works even if the mesh is closed or has mixed submeshes.
    /// </summary>
    /// <returns>true if any cap triangles were added</returns>
    public static bool AddCapFromPlaneSection(
        Mesh mesh,
        Vector3 planePointLocal,
        Vector3 planeNormalLocal,
        bool flipNormal = false,
        float weldEps = 5e-4f,
        float tolOnPlane = 2e-4f,
        float minLoopArea = 1e-5f)
    {
        if (mesh == null || mesh.vertexCount == 0) return false;
        var n = planeNormalLocal.normalized;

        // 0) Build an orthonormal basis (u,v,n) for UVs and triangulation 2D coords
        Vector3 up = Mathf.Abs(Vector3.Dot(n, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
        Vector3 u = Vector3.Normalize(Vector3.Cross(up, n));
        Vector3 v = Vector3.Cross(n, u);

        var verts = mesh.vertices;
        var tris  = mesh.triangles;
        if (verts == null || verts.Length == 0 || tris == null || tris.Length == 0) return false;

        // 1) Collect section segments by intersecting plane with each triangle (skip coplanar within tol)
        var segments = new List<(Vector3 a, Vector3 b)>();
        for (int t = 0; t < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t+1], i2 = tris[t+2];
            Vector3 p0 = verts[i0], p1 = verts[i1], p2 = verts[i2];

            float d0 = Vector3.Dot(p0 - planePointLocal, n);
            float d1 = Vector3.Dot(p1 - planePointLocal, n);
            float d2 = Vector3.Dot(p2 - planePointLocal, n);

            bool c0 = Mathf.Abs(d0) <= tolOnPlane;
            bool c1 = Mathf.Abs(d1) <= tolOnPlane;
            bool c2 = Mathf.Abs(d2) <= tolOnPlane;

            // If triangle is coplanar → skip (they're the "wall" polys; we will rebuild the cap)
            if (c0 && c1 && c2) continue;

            // Find intersections for edges that cross the plane
            TryEdge(p0, d0, p1, d1, out Vector3? i01);
            TryEdge(p1, d1, p2, d2, out Vector3? i12);
            TryEdge(p2, d2, p0, d0, out Vector3? i20);

            var hits = new List<Vector3>(2);
            if (i01.HasValue) hits.Add(i01.Value);
            if (i12.HasValue) hits.Add(i12.Value);
            if (i20.HasValue) hits.Add(i20.Value);

            if (hits.Count == 2)
                segments.Add((hits[0], hits[1]));
        }

        // 2) Weld segment endpoints and stitch into ordered loops in 2D (u,v)
        if (segments.Count == 0) return false;

        // Quantize endpoints for robust graph building
        var q2idx = new Dictionary<(int,int), int>();
        var pts2D = new List<Vector2>();  // welded 2D points
        var pts3D = new List<Vector3>();  // original 3D (mesh-local) points

        int QuantizeAdd(Vector3 p)
        {
            // project to 2D
            Vector3 d = p - planePointLocal;
            var q2 = new Vector2(Vector3.Dot(d, u), Vector3.Dot(d, v));
            int qx = Mathf.RoundToInt(q2.x / weldEps);
            int qy = Mathf.RoundToInt(q2.y / weldEps);
            var key = (qx, qy);
            if (q2idx.TryGetValue(key, out int id)) return id;
            id = pts2D.Count;
            q2idx[key] = id;
            pts2D.Add(q2);
            pts3D.Add(p);
            return id;
        }

        // Build adjacency for undirected polyline graph
        var adj = new Dictionary<int, List<int>>();
        void AddEdge(int a, int b)
        {
            if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<int>(2);
            if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<int>(2);
            la.Add(b); lb.Add(a);
        }

        foreach (var seg in segments)
        {
            int a = QuantizeAdd(seg.a);
            int b = QuantizeAdd(seg.b);
            if (a != b) AddEdge(a, b);
        }

        // 3) Walk closed loops
        var loops = new List<List<int>>();
        var used = new HashSet<(int,int)>();

        foreach (var kv in adj)
        {
            int start = kv.Key;
            foreach (int next in kv.Value)
            {
                if (used.Contains((start, next))) continue;

                var loop = new List<int>();
                int prev = start, curr = next;
                loop.Add(prev);

                while (true)
                {
                    loop.Add(curr);
                    used.Add((prev, curr));
                    used.Add((curr, prev)); // mark both directions

                    if (!adj.TryGetValue(curr, out var neigh) || neigh.Count == 0) break;
                    int nxt = -1;
                    if (neigh.Count == 1) { nxt = neigh[0]; }
                    else { nxt = (neigh[0] != prev) ? neigh[0] : neigh[1]; }

                    if (nxt == -1) break;
                    if (nxt == start) { loop.Add(start); break; }
                    prev = curr; curr = nxt;

                    if (loop.Count > 200000) break; // safety
                }

                // Clean: remove duplicate last if closed
                if (loop.Count >= 3 && loop[0] == loop[^1]) loop.RemoveAt(loop.Count - 1);
                if (loop.Count >= 3) loops.Add(loop);
            }
        }

        if (loops.Count == 0) return false;

        // 4) Build LibTess contours with EvenOdd rule (holes preserved)
        var tess = new LT.Tess();
        foreach (var idxLoop in loops)
        {
            var ring2 = new List<Vector2>(idxLoop.Count);
            foreach (var vi in idxLoop) ring2.Add(pts2D[vi]);

            ring2 = OrderedWeld2D(ring2, weldEps);
            ring2 = RemoveColinear(ring2, 1e-8f);
            if (ring2.Count < 3) continue;

            float area = SignedArea(ring2);
            if (Mathf.Abs(area) < minLoopArea) continue;

            bool isOuter = area > 0f; // in (u,v,n) right-handed coords, positive area means CCW

            var contour = new LT.ContourVertex[ring2.Count];
            for (int i = 0; i < ring2.Count; i++)
                contour[i].Position = new LT.Vec3(ring2[i].x, ring2[i].y, 0);

            tess.AddContour(contour, isOuter ? LT.ContourOrientation.CounterClockwise
                                             : LT.ContourOrientation.Clockwise);
        }

        // AFTER
        tess.Tessellate(LT.WindingRule.EvenOdd, LT.ElementType.Polygons, 3);

        // validate output
        if (tess.ElementCount == 0 || tess.Vertices == null || tess.Vertices.Length < 3)
            return false;


        // 5) Append cap into the mesh (submesh 0)
        var newVerts = new List<Vector3>(tess.Vertices.Length);
        var newNormals = new List<Vector3>(tess.Vertices.Length);
        var newUVs = new List<Vector2>(tess.Vertices.Length);

        Vector3 capNormal = flipNormal ? -n : n;
        for (int i = 0; i < tess.Vertices.Length; i++)
        {
            var p = tess.Vertices[i].Position;
            Vector3 localPos = planePointLocal + u * p.X + v * p.Y;
            newVerts.Add(localPos);
            newNormals.Add(capNormal);
            newUVs.Add(new Vector2(p.X, p.Y));
        }

        var newTris = new List<int>(tess.ElementCount * 3);
        int baseIndex = mesh.vertexCount;
        for (int e = 0; e < tess.ElementCount; e++)
        {
            int ia = tess.Elements[e * 3 + 0];
            int ib = tess.Elements[e * 3 + 1];
            int ic = tess.Elements[e * 3 + 2];
            if (flipNormal) { (ib, ic) = (ic, ib); }
            newTris.Add(baseIndex + ia);
            newTris.Add(baseIndex + ib);
            newTris.Add(baseIndex + ic);
        }

        var outVerts = mesh.vertices.ToList(); outVerts.AddRange(newVerts);
        var outNorms = (mesh.normals != null && mesh.normals.Length == mesh.vertexCount)
            ? mesh.normals.ToList()
            : Enumerable.Repeat(Vector3.zero, mesh.vertexCount).ToList();
        outNorms.AddRange(newNormals);

        var outUVs = (mesh.uv != null && mesh.uv.Length == mesh.vertexCount)
            ? mesh.uv.ToList()
            : Enumerable.Repeat(Vector2.zero, mesh.vertexCount).ToList();
        outUVs.AddRange(newUVs);

        var outTris = mesh.triangles.ToList(); outTris.AddRange(newTris);

        mesh.Clear();
        mesh.SetVertices(outVerts);
        mesh.SetNormals(outNorms);
        mesh.SetUVs(0, outUVs);
        mesh.SetTriangles(outTris, 0);
        mesh.RecalculateBounds();

        return newTris.Count > 0;

        // ------- local helpers --------
        static float SignedArea(IList<Vector2> poly)
        {
            double A = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                var q = poly[(i + 1) % poly.Count];
                A += (double)p.x * q.y - (double)q.x * p.y;
            }
            return (float)(0.5 * A);
        }

        static List<Vector2> OrderedWeld2D(List<Vector2> pts, float eps)
        {
            var outPts = new List<Vector2>(pts.Count);
            if (pts.Count == 0) return outPts;
            Vector2 prev = pts[0];
            outPts.Add(prev);
            for (int i = 1; i < pts.Count; i++)
            {
                if ((pts[i] - prev).sqrMagnitude > eps * eps)
                {
                    outPts.Add(pts[i]);
                    prev = pts[i];
                }
            }
            if (outPts.Count >= 3 && (outPts[0] - outPts[^1]).sqrMagnitude <= eps * eps)
                outPts.RemoveAt(outPts.Count - 1);
            return outPts;
        }

        static List<Vector2> RemoveColinear(List<Vector2> pts, float eps)
        {
            if (pts.Count < 3) return pts;
            var outPts = new List<Vector2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[(i - 1 + pts.Count) % pts.Count];
                var b = pts[i];
                var c = pts[(i + 1) % pts.Count];
                var ab = (b - a);
                var bc = (c - b);
                float cross = ab.x * bc.y - ab.y * bc.x;
                if (Mathf.Abs(cross) > eps) outPts.Add(b);
            }
            return outPts.Count >= 3 ? outPts : pts;
        }

        // Intersects edge (pA,dA) -> (pB,dB) with plane d==0 and returns point if valid
        static void TryEdge(Vector3 pA, float dA, Vector3 pB, float dB, out Vector3? hit)
        {
            hit = null;
            // Opposite signs → a crossing; allow endpoints that lie on plane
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
}
