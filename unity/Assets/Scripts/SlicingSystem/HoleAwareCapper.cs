using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Poly2Tri;

public static class HoleAwareCapper
{
    struct Edge { public int a, b; public Edge(int i, int j) { if (i < j){a=i;b=j;} else{a=j;b=i;} } }
    struct Loop2D { public List<Vector2> pts; public float area; }

    /// <summary>
    /// Adds a hole-aware cap to <mesh> in-place. Assumes the cut boundary already lies on <localPlane>.
    /// </summary>
    public static void AddCapWithHoles(
        Mesh mesh,
        Vector3 localPlaneOrigin,
        Vector3 localPlaneNormal,
        bool flipNormal = false,
        float weldEps = 1e-4f)
    {
        if (!mesh || mesh.vertexCount == 0) return;

        var verts = mesh.vertices;
        var tris  = mesh.triangles;

        // 1) Collect boundary edges (edges referenced by exactly one triangle)
        var edgeCounts = new Dictionary<Edge, int>(tris.Length);
        for (int t = 0; t < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t+1], i2 = tris[t+2];
            Inc(edgeCounts, new Edge(i0, i1));
            Inc(edgeCounts, new Edge(i1, i2));
            Inc(edgeCounts, new Edge(i2, i0));
        }
        var boundaryEdges = edgeCounts.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToList();
        if (boundaryEdges.Count == 0) return; // nothing to cap

        // Vertex -> boundary neighbors graph
        var nbrs = new Dictionary<int, List<int>>();
        void AddNbr(int u, int v) { if (!nbrs.TryGetValue(u, out var L)) nbrs[u]=L=new List<int>(2); L.Add(v); }
        foreach (var e in boundaryEdges) { AddNbr(e.a, e.b); AddNbr(e.b, e.a); }

        // 2) Stitch boundary edges into closed loops (index loops)
        var visited = new HashSet<int>();
        var loopsIdx = new List<List<int>>();
        foreach (var kvp in nbrs)
        {
            int start = kvp.Key;
            if (visited.Contains(start)) continue;

            var loop = new List<int>();
            int curr = start, prev = -1;
            while (true)
            {
                loop.Add(curr);
                visited.Add(curr);
                var nlist = nbrs[curr];
                int next = -1;
                if (nlist.Count == 1) { next = nlist[0]; }
                else if (nlist.Count >= 2)
                {
                    next = (nlist[0] != prev) ? nlist[0] : nlist[1];
                }
                if (next == -1 || next == start) break;
                prev = curr;
                curr = next;
                if (visited.Contains(curr) && curr != start) break; // safety
            }
            if (loop.Count >= 3) loopsIdx.Add(CleanLoop(loop));
        }

        if (loopsIdx.Count == 0) return;

        // 3) Build plane basis (U,V) in local space
        Vector3 n = localPlaneNormal.normalized;
        Vector3 up = Mathf.Abs(Vector3.Dot(n, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up;
        Vector3 u = Vector3.Normalize(Vector3.Cross(up, n));
        Vector3 v = Vector3.Cross(n, u);

        // project 3D -> 2D (plane-local)
        var loops2D = new List<Loop2D>(loopsIdx.Count);
        foreach (var loop in loopsIdx)
        {
            var pts2 = new List<Vector2>(loop.Count);
            foreach (int vi in loop)
            {
                Vector3 p = verts[vi] - localPlaneOrigin; // local offset
                pts2.Add(new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v)));
            }
            // weld tiny dupes
            pts2 = Weld2D(pts2, weldEps);
            if (pts2.Count >= 3)
                loops2D.Add(new Loop2D { pts = pts2, area = SignedArea(pts2) });
        }
        if (loops2D.Count == 0) return;

        // 4) Split into outers (area>0) and holes (area<0) in a right-handed (u,v,n) frame
        var outers = new List<Loop2D>();
        var inners = new List<Loop2D>();
        foreach (var L in loops2D)
        {
            if (L.area > 0) outers.Add(L); else inners.Add(L);
        }
        // Map holes to smallest containing outer
        var holesForOuter = new Dictionary<int, List<Loop2D>>();
        for (int i=0;i<outers.Count;i++) holesForOuter[i] = new List<Loop2D>();
        foreach (var h in inners)
        {
            Vector2 p = h.pts[0];
            int best = -1; float bestArea = float.PositiveInfinity;
            for (int oi=0; oi<outers.Count; oi++)
            {
                if (PointInPoly(p, outers[oi].pts))
                {
                    float a = outers[oi].area;
                    if (a < bestArea) { bestArea = a; best = oi; }
                }
            }
            if (best >= 0) holesForOuter[best].Add(h);
        }

        // 5) Triangulate each polygon-with-holes using Poly2Tri (DTSweep)
        var newVerts = new List<Vector3>();
        var newNormals = new List<Vector3>();
        var newUVs = new List<Vector2>();
        var newTris = new List<int>();

        Vector3 capNormal = flipNormal ? -n : n;
        int baseIndex = mesh.vertexCount; // starting index for appended verts

        for (int oi=0; oi<outers.Count; oi++)
        {
            var outer = EnsureCCW(outers[oi]);
            var poly = new Polygon(outer.pts.Select(p => new PolygonPoint(p.x, p.y)).ToList());

            foreach (var hole in holesForOuter[oi])
            {
                var H = EnsureCW(hole);
                poly.AddHole(new Polygon(H.pts.Select(p => new PolygonPoint(p.x, p.y)).ToList()));
            }

            // --- CHANGED: use DTSweep API instead of P2T.Triangulate ---
            var ctx = new DTSweepContext();
            ctx.PrepareTriangulation(poly);
            DTSweep.Triangulate(ctx);
            // -----------------------------------------------------------

            // emit vertices per triangle; weld by 2D quantization
            var indexMap = new Dictionary<(int,int), int>();
            int Weld(Vector2 q)
            {
                int qx = Mathf.RoundToInt(q.x / weldEps);
                int qy = Mathf.RoundToInt(q.y / weldEps);
                var key = (qx, qy);
                if (indexMap.TryGetValue(key, out int idx)) return idx;

                Vector3 localPos = localPlaneOrigin + u*q.x + v*q.y; // still in mesh local space
                newVerts.Add(localPos);
                newNormals.Add(capNormal);
                newUVs.Add(q);
                idx = baseIndex + newVerts.Count - 1;
                indexMap[key] = idx;
                return idx;
            }

            foreach (var tri in poly.Triangles)
            {
                var a = new Vector2((float)tri.Points[0].X, (float)tri.Points[0].Y);
                var b = new Vector2((float)tri.Points[1].X, (float)tri.Points[1].Y);
                var c = new Vector2((float)tri.Points[2].X, (float)tri.Points[2].Y);

                if (flipNormal) { (b, c) = (c, b); } // flip winding for lower side

                newTris.Add(Weld(a));
                newTris.Add(Weld(b));
                newTris.Add(Weld(c));
            }
        }

        // 6) Append to mesh (single submesh)
        var outVerts = verts.ToList(); outVerts.AddRange(newVerts);
        var outNorms = (mesh.normals != null && mesh.normals.Length == verts.Length) ? mesh.normals.ToList() : null;
        if (outNorms == null) outNorms = Enumerable.Repeat(Vector3.zero, verts.Length).ToList();
        outNorms.AddRange(newNormals);

        var outUV = (mesh.uv != null && mesh.uv.Length == verts.Length) ? mesh.uv.ToList() : Enumerable.Repeat(Vector2.zero, verts.Length).ToList();
        outUV.AddRange(newUVs);

        var outTri = tris.ToList(); outTri.AddRange(newTris);

        mesh.Clear();
        mesh.SetVertices(outVerts);
        mesh.SetNormals(outNorms);
        mesh.SetUVs(0, outUV);
        mesh.SetTriangles(outTri, 0);
        mesh.RecalculateBounds();

        // helpers --------------
        static void Inc(Dictionary<Edge,int> dict, Edge e){ dict.TryGetValue(e, out int c); dict[e]=c+1; }
        static float SignedArea(IList<Vector2> poly)
        {
            double A=0; for(int i=0;i<poly.Count;i++){ var p=poly[i]; var q=poly[(i+1)%poly.Count]; A += (double)p.x*q.y - (double)q.x*p.y; }
            return (float)(0.5 * A);
        }
        static bool PointInPoly(Vector2 p, IList<Vector2> poly)
        {
            bool inside=false;
            for (int i=0,j=poly.Count-1;i<poly.Count;j=i++)
            {
                var pi=poly[i]; var pj=poly[j];
                bool inter=((pi.y>p.y)!=(pj.y>p.y)) && (p.x < (pj.x-pi.x)*(p.y-pi.y)/(pj.y-pi.y + 1e-12f)+pi.x);
                if (inter) inside=!inside;
            }
            return inside;
        }
        static Loop2D EnsureCCW(Loop2D L){ if (L.area < 0){ L.pts.Reverse(); L.area = -L.area; } return L; }
        static Loop2D EnsureCW(Loop2D L){ if (L.area > 0){ L.pts.Reverse(); L.area = -L.area; } return L; }

        static List<int> CleanLoop(List<int> loop)
        {
            if (loop.Count < 3) return loop;
            var res = new List<int>(loop.Count);
            int prev = -1;
            foreach (var idx in loop)
            {
                if (idx == prev) continue;
                res.Add(idx);
                prev = idx;
            }
            if (res.Count >= 2 && res[0] == res[^1]) res.RemoveAt(res.Count-1);
            return res;
        }
        static List<Vector2> Weld2D(List<Vector2> pts, float eps)
        {
            var map = new Dictionary<(int,int), Vector2>();
            foreach (var p in pts)
            {
                int qx = Mathf.RoundToInt(p.x / eps);
                int qy = Mathf.RoundToInt(p.y / eps);
                var key = (qx,qy);
                if (!map.ContainsKey(key)) map[key] = p;
            }
            return map.Values.ToList();
        }
    }
}
