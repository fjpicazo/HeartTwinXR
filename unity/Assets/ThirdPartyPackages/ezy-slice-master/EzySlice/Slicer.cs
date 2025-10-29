using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq; // <-- Added for LINQ methods
using LT = LibTessDotNet; // <-- Added for LibTessDotNet

namespace EzySlice
{
    /**
     * Contains methods for slicing GameObjects
     */
    public sealed class Slicer
    {
        /**
         * An internal class for storing internal submesh values
         */
        internal class SlicedSubmesh
        {
            public readonly List<Triangle> upperHull = new List<Triangle>();
            public readonly List<Triangle> lowerHull = new List<Triangle>();

            // --- FIX CS0023: Check Count before accessing index ---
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
            // --- End Fix ---

            // A valid slice requires geometry on both sides
            public bool isValid {
                get {
                    return upperHull.Count > 0 && lowerHull.Count > 0;
                }
            }
        }

        /**
         * Slice a GameObject using a world-space plane.
         */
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

            // Check if material array length matches submesh count. If not, log a warning but proceed cautiously.
            if (materials.Length != submeshCount) {
                Debug.LogWarning($"EzySlice::Slice -> {obj.name} Material array length ({materials.Length}) does not match submesh count ({submeshCount}). Material assignment in the sliced objects might be incorrect.");
            }

            // Determine the submesh index for the cross-section material
            int crossIndex = materials.Length; // Default to adding a new material slot if no match or no crossMaterial

            if (crossMaterial != null) {
                bool foundMatch = false;
                for (int i = 0; i < materials.Length; i++) { // Use materials.Length which might be different from submeshCount
                    if (materials[i] == crossMaterial) {
                        crossIndex = i; // Use existing slot if material matches
                        foundMatch = true;
                        break;
                    }
                }
                // If no match found, keep crossIndex at materials.Length to signify appending
                 if (!foundMatch) crossIndex = materials.Length;
            }
             else {
                 // If no cross material specified, explicitly set index for appending
                 // Use submeshCount here as CreateHull will structure based on original submeshes + cap
                 crossIndex = submeshCount;
             }


            // Perform the slice using the mesh and the local plane
            return Slice(mesh, pl, crossRegion, crossIndex);
        }

        /**
         * Slice the mesh using the Plane.
         * MODIFIED: Replaced EzySlice's triangulator with LibTessDotNet for hole-aware capping.
         */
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

            // Capping Data Structures
            List<Vector2> cap_pts2D = new List<Vector2>();           // Stores unique 2D points for the cap
            Dictionary<int, List<int>> cap_adj = new Dictionary<int, List<int>>(); // Adjacency graph using indices into cap_pts2D
            Dictionary<(int, int), int> cap_q2idx = new Dictionary<(int, int), int>(); // Quantizer map: (qx, qy) -> index in cap_pts2D
            Vector3? planePointLocal = null; // Origin for 2D projection
            float weldEps = 5e-4f; // Welding tolerance

            // Basis Vectors
            Vector3 n = pl.normal;
            Vector3 u, v;
            ComputeBasisVectors(n, out u, out v);

            IntersectionResult result = new IntersectionResult();
            bool genUV = uv != null && verts.Length == uv.Length;
            bool genNorm = norm != null && verts.Length == norm.Length;
            bool genTan = tan != null && verts.Length == tan.Length;

            Debug.Log($"[EzySlice Modified] Slicing Mesh '{sharedMesh.name}'. Verts={verts.Length}, Submeshes={submeshCount}. Attributes: UV={genUV}, Norm={genNorm}, Tan={genTan}");

            // --- Process Triangles & Build Adjacency Graph for Cap ---
            int totalTrisProcessed = 0;
            int totalIntersections = 0;
            for (int submesh = 0; submesh < submeshCount; submesh++)
            {
                int[] indices = sharedMesh.GetTriangles(submesh);
                int indicesCount = indices.Length;
                if (indicesCount == 0 || indicesCount % 3 != 0) {
                    slices[submesh] = new SlicedSubmesh();
                    Debug.LogWarning($"[EzySlice Modified] Submesh {submesh} has invalid triangle count ({indicesCount}). Skipping.");
                    continue;
                }

                SlicedSubmesh currentSubmeshSlice = new SlicedSubmesh();
                totalTrisProcessed += indicesCount / 3;

                for (int index = 0; index < indicesCount; index += 3)
                {
                    int i0 = indices[index + 0], i1 = indices[index + 1], i2 = indices[index + 2];
                    if (i0 >= verts.Length || i1 >= verts.Length || i2 >= verts.Length){
                        Debug.LogWarning($"[EzySlice Modified] Invalid vertex index in submesh {submesh}. Skipping triangle.");
                        continue;
                    }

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
                            if (!planePointLocal.HasValue) planePointLocal = pA3D; // Set plane origin based on first intersection

                            // Get *new* indices (0, 1, 2...) for the unique 2D cap points
                            int a_idx = GetCapPointIndex(pA3D, cap_pts2D, cap_q2idx, planePointLocal.Value, u, v, n, weldEps);
                            int b_idx = GetCapPointIndex(pB3D, cap_pts2D, cap_q2idx, planePointLocal.Value, u, v, n, weldEps);

                            if (a_idx != b_idx) AddAdjEdge(cap_adj, a_idx, b_idx);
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
            Debug.Log($"[EzySlice Modified] Processed {totalTrisProcessed} triangles, found {totalIntersections} intersections yielding {cap_adj.Count} cap nodes.");


            // --- Generate Hole-Aware Cap ---
            List<Triangle> customCapTriangles = null;
            if (cap_adj.Count >= 3 && cap_pts2D.Count >= 3 && planePointLocal.HasValue) {
                Debug.Log("[EzySlice Modified] Starting Hole-Aware Capping...");
                customCapTriangles = GenerateHoleAwareCap(cap_adj, cap_pts2D, planePointLocal.Value, pl.normal, u, v, region);
                if (customCapTriangles == null || customCapTriangles.Count == 0) Debug.LogWarning("[EzySlice Modified] Hole-Aware Capping failed to generate triangles.");
                else Debug.Log($"[EzySlice Modified] Generated {customCapTriangles.Count} cap triangles.");
            } else { Debug.LogWarning($"[EzySlice Modified] Not enough unique intersection points ({cap_pts2D.Count}) or nodes ({cap_adj.Count}) found, or plane origin not set. Skipping capping."); }

            // --- Check if slicing produced results ---
            bool slicingOccurred = slices.Any(s => s != null && (s.isValid || s.upperHull.Count > 0 || s.lowerHull.Count > 0));

            if (slicingOccurred || (customCapTriangles != null && customCapTriangles.Count > 0)) {
                // Pass crossIndex only for material assignment hint, CreateHull ignores it for geometry structure
                return CreateFrom(slices, customCapTriangles, crossIndex);
            }

            Debug.LogWarning("[EzySlice Modified] No slicing occurred and no cap generated.");
            return null;
        }

        // Helper to compute basis vectors robustly
        private static void ComputeBasisVectors(Vector3 normal, out Vector3 u, out Vector3 v)
        {
             // Use a fixed axis (like right or forward) that's unlikely to be parallel to the normal
             Vector3 refVector = Mathf.Abs(Vector3.Dot(normal, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
             u = Vector3.Normalize(Vector3.Cross(refVector, normal)); // u is perpendicular to normal and refVector
             v = Vector3.Cross(normal, u); // v is perpendicular to normal and u
        }


        // Simplified Welding - Returns index into cap_pts2D
        private static int GetCapPointIndex(Vector3 p3D, List<Vector2> cap_pts2D, Dictionary<(int, int), int> cap_q2idx,
                                          Vector3 planeOrigin, Vector3 u, Vector3 v, Vector3 n, float weldEps)
        {
            // Project the 3D point onto the 2D plane
            Vector3 d = p3D - planeOrigin;
            Vector3 p3D_proj = p3D - Vector3.Dot(d, n) * n;
            Vector3 d_proj = p3D_proj - planeOrigin;
            var p2D = new Vector2(Vector3.Dot(d_proj, u), Vector3.Dot(d_proj, v));

            // Quantize the 2D position
            int qx = Mathf.RoundToInt(p2D.x / weldEps);
            int qy = Mathf.RoundToInt(p2D.y / weldEps);
            var key = (qx, qy);

            // Check if another point already exists at this quantized position
            if (cap_q2idx.TryGetValue(key, out var existingIndex))
            {
                // Found existing point, return its index
                return existingIndex;
            }
            else
            {
                // New unique point. Add to lists and return new index.
                int newIndex = cap_pts2D.Count;
                cap_pts2D.Add(p2D);         // Add the 2D position
                cap_q2idx[key] = newIndex; // Map quantizer key to the new index
                return newIndex;
            }
        }


        // Helper to add edges to the adjacency graph (uses new indices)
        private static void AddAdjEdge(Dictionary<int, List<int>> adj, int a_idx, int b_idx)
        {
             if (!adj.TryGetValue(a_idx, out var la)) adj[a_idx] = la = new List<int>(2);
             if (!adj.TryGetValue(b_idx, out var lb)) adj[b_idx] = lb = new List<int>(2);
             if (!la.Contains(b_idx)) la.Add(b_idx);
             if (!lb.Contains(a_idx)) lb.Add(a_idx);
        }

        // --- ✂️✂️✂️ CAPPING LOGIC (mostly unchanged, takes List<Vector2>) ✂️✂️✂️ ---
        private static List<Triangle> GenerateHoleAwareCap(Dictionary<int, List<int>> adj, List<Vector2> pts2D,
                                                          Vector3 planeOrigin, Vector3 planeNormal, Vector3 u, Vector3 v,
                                                          TextureRegion region, float minLoopArea = 1e-5f)
        {
             Debug.Log($"[EzySlice Modified - Capping] Starting Cap Generation. Nodes: {adj.Count}, 2D Points: {pts2D.Count}");
             if (adj.Count < 3 || pts2D.Count < 3) { Debug.LogWarning("[EzySlice Modified - Capping] Not enough nodes or points for capping."); return null; }

             // 1. Stitch Loops (Angular Sweep - More Robust)
             var usedEdges = new HashSet<(int, int)>();
             var loops = new List<List<int>>(); // List of indices into pts2D
             int potentialStarts = 0;

             foreach (var kv in adj.OrderBy(k => k.Key)) // Iterate through nodes by index
             {
                 int start = kv.Key;
                 if (start >= pts2D.Count) { Debug.LogError($"Invalid start index {start} vs pts2D count {pts2D.Count}"); continue; } // Safety Check
                 if (kv.Value == null || kv.Value.Count == 0) continue; // Skip nodes with no neighbours
                 potentialStarts++;

                 foreach (int firstNext in kv.Value.OrderBy(i => i)) // Iterate through neighbours
                 {
                     if (firstNext >= pts2D.Count) { Debug.LogError($"Invalid firstNext index {firstNext} from {start} vs pts2D count {pts2D.Count}"); continue; } // Safety Check

                     var edgeKey = (Mathf.Min(start, firstNext), Mathf.Max(start, firstNext));
                     if (usedEdges.Contains(edgeKey)) continue;

                     var loop = new List<int>(adj.Count / 2);
                     int prev = start, curr = firstNext;
                     loop.Add(prev);
                     int guard = 0;
                     bool loopClosed = false;

                     for (; guard < adj.Count + 10; guard++) // Adjust guard limit based on node count
                     {
                         loop.Add(curr);
                         edgeKey = (Mathf.Min(prev, curr), Mathf.Max(prev, curr));
                         usedEdges.Add(edgeKey);

                         if (!adj.TryGetValue(curr, out var nb) || nb.Count == 0) {
                              Debug.LogWarning($"[{start}->{firstNext}] Stitch Stop: Dead end @ {curr}. Loop size: {loop.Count}");
                              break; // Dead end - cannot continue loop
                         }

                         int nxt = -1;
                         float bestAngle = -Mathf.PI * 2.0f - 1.0f; // Initialize lower than any possible angle

                         // Check indices before accessing pts2D
                         if (prev >= pts2D.Count || curr >= pts2D.Count) {
                             Debug.LogError($"[EzySlice Modified - Capping] Stitching Error: Invalid index {prev} or {curr} vs pts2D count {pts2D.Count}");
                             loop.Clear(); // Invalidate this attempt
                             break;
                         }
                         Vector2 vPrevToCurr = (pts2D[curr] - pts2D[prev]);


                         if (vPrevToCurr.sqrMagnitude < 1e-12f) // Points are identical or extremely close
                         {
                              nxt = -1;
                              // Find first valid *distinct* neighbor not going back
                              foreach(int cand in nb) {
                                   // Added index check for cand
                                  if (cand != prev && cand < pts2D.Count && (pts2D[cand] - pts2D[curr]).sqrMagnitude > 1e-12f) {
                                      nxt = cand;
                                      break; // Take the first distinct non-prev neighbor
                                  }
                              }
                              if (nxt == -1) {
                                   // If the only option IS prev, allow backtracking (can happen in sharp corners/spikes)
                                   if (nb.Count == 1 && nb[0] == prev) {
                                       nxt = prev;
                                       Debug.LogWarning($"[{start}->{firstNext}] Allowing backtrack from duplicate {curr} to {prev} as only option.");
                                   } else {
                                       Debug.LogWarning($"[{start}->{firstNext}] Stitch Stop @ duplicate {curr}: No distinct next pt found. Neighbors=[{string.Join(",", nb)}], Prev={prev}.");
                                       break; // Truly stuck
                                   }
                              }
                         }
                         else // Normal case: find the left-most turn
                         {
                             vPrevToCurr.Normalize();
                             int candidateCount = 0;
                             bool foundNonBacktrackOption = false;
                             for (int i = 0; i < nb.Count; i++)
                             {
                                 int cand = nb[i];
                                 // Added index check for cand
                                 if (cand >= pts2D.Count) { Debug.LogError($"Invalid candidate index {cand} from {curr} vs pts2D count {pts2D.Count}"); continue; } // Safety Check

                                 // Skip prev unless it's the only option
                                 bool isBacktrack = (cand == prev);
                                 if (isBacktrack && nb.Count > 1) continue;

                                 Vector2 vCurrToCand = (pts2D[cand] - pts2D[curr]);
                                 if (vCurrToCand.sqrMagnitude < 1e-12f) continue; // Skip duplicate candidate point
                                 vCurrToCand.Normalize();
                                 candidateCount++;
                                 if (!isBacktrack) foundNonBacktrackOption = true;

                                 float angle = Mathf.Atan2(vPrevToCurr.x * vCurrToCand.y - vPrevToCurr.y * vCurrToCand.x, Vector2.Dot(vPrevToCurr, vCurrToCand));

                                 // If backtracking is the ONLY option, treat its angle as highly positive
                                 if (isBacktrack && nb.Count == 1) { angle = Mathf.PI * 2.0f; }

                                 if (angle >= bestAngle - 1e-5f) { // Compare with tolerance
                                     if (Mathf.Abs(angle - bestAngle) < 1e-5f) { // Tie-breaking
                                         if (nxt == start && cand != start) { // Prefer non-start node
                                              bestAngle = angle; nxt = cand;
                                         }
                                         // Optional: Add distance preference?
                                     } else { // New best angle
                                          bestAngle = angle; nxt = cand;
                                     }
                                 }
                             } // End neighbor loop

                              // Validation after checking neighbors
                              if (nxt == -1 && candidateCount > 0) { Debug.LogWarning($"[{start}->{firstNext}] Stitch Stop: Could not select valid next node from {curr}. Candidates={candidateCount}. Neighbors=[{string.Join(",", nb)}], Prev={prev}, BestAngle={bestAngle}"); break; }
                              else if (nxt == -1 && candidateCount == 0) { Debug.LogWarning($"[{start}->{firstNext}] Stitch Stop: No valid candidates from {curr}. Neighbors=[{string.Join(",", nb)}], Prev={prev}"); break; }

                              // Check if logic forced a backtrack incorrectly
                              if (nxt == prev && foundNonBacktrackOption) {
                                  Debug.LogError($"[{start}->{firstNext}] Stitching logic error: Backtracking from {curr} to {prev} despite other options. BestAngle={bestAngle}");
                                  nxt = -1; // Force break
                                  break;
                              }
                         } // End normal case

                         if (nxt == start) { loop.Add(start); loopClosed = true; break; } // Closed the loop
                         if (nxt == -1) { Debug.LogError($"[{start}->{firstNext}] Stitching failed: nxt = -1 from {curr}."); break; } // Should be caught above

                         var nextEdgeKey = (Mathf.Min(curr, nxt), Mathf.Max(curr, nxt));
                         if (usedEdges.Contains(nextEdgeKey)) {
                              Debug.LogWarning($"[{start}->{firstNext}] Stitch Stop: Next edge {curr}<->{nxt} already used. Attempting to close loop.");
                              if (nxt == start) { loop.Add(start); loopClosed = true; } // Force close if returns to start
                              break;
                         }
                         prev = curr; curr = nxt;
                     } // End guard loop

                     if (guard >= adj.Count + 9) Debug.LogWarning($"[{start}->{firstNext}] Stitching hit safety guard limit! Loop Closed: {loopClosed}");

                     // Validate and Add Loop
                     if (loopClosed && loop.Count >= 3) {
                         loop.RemoveAt(loop.Count - 1);
                         if (loop.Count >= 3 && IsSimplePolygon(loop, pts2D)) {
                             loops.Add(loop); Debug.Log($"[{start}->{firstNext}] Stitched valid loop[{loops.Count-1}] verts={loop.Count}.");
                         }
                         else { Debug.LogWarning($"[{start}->{firstNext}] Loop too small ({loop.Count}) or not simple post-cleaning."); }
                     } else if (loop.Count > 0) { Debug.LogWarning($"[{start}->{firstNext}] Failed to close loop. LastNode={loop.LastOrDefault()}, EndedAtNode={curr}, Guard={guard}, Verts={loop.Count}"); }
                      else { Debug.LogWarning($"[{start}->{firstNext}] Loop generation resulted in empty loop."); }
                 } // End foreach firstNext
             } // End foreach start node
             Debug.Log($"[EzySlice Modified - Capping] Potential starts: {potentialStarts}. Found {loops.Count} raw loops.");
             if (loops.Count == 0) { Debug.LogWarning("No loops were successfully stitched."); return null; }


             // 2. Clean Rings, Calculate Area, Remove Collinear
             var rings = new List<List<Vector2>>();
             var ringAreas = new List<float>();
             int loopIndex = 0;
             foreach (var loopIndices in loops) {
                 var ring2D = new List<Vector2>(loopIndices.Count);
                 bool missingPoint = false;
                 foreach (int index in loopIndices) {
                     if (index >= 0 && index < pts2D.Count) { ring2D.Add(pts2D[index]); } // Use direct index
                     else { Debug.LogError($"Ring Cleaning Error: Invalid index {index}! Loop was: [{string.Join(",", loopIndices)}]"); missingPoint = true; break; }
                 }
                 if (missingPoint || ring2D.Count < 3) { Debug.LogWarning($"Skipping loop {loopIndex} due to missing points or size < 3."); loopIndex++; continue; }

                 int originalCount = ring2D.Count;
                 ring2D = RemoveCollinear(ring2D, 1e-14f); // Use squared tolerance
                 if (ring2D.Count < 3) { Debug.LogWarning($"Loop {loopIndex} became too small after collinear removal (orig: {originalCount}, final: {ring2D.Count})."); loopIndex++; continue; }

                 float area = SignedArea(ring2D);
                 if (Mathf.Abs(area) < minLoopArea) { Debug.LogWarning($"Loop {loopIndex} area {area} is below minimum {minLoopArea}. Skipping."); loopIndex++; continue; }

                 rings.Add(ring2D);
                 ringAreas.Add(area);
                 loopIndex++;
             }
             Debug.Log($"[EzySlice Modified - Capping] Cleaned/Simplified to {rings.Count} valid rings (min area: {minLoopArea}).");
             if (rings.Count == 0) return null;

             // 3. Robust Winding & Tessellation Setup
             int nLoops = rings.Count;
             int outerLoopIndex = -1;
             float maxAbsArea = 0;
             for (int i = 0; i < nLoops; i++) {
                 float absArea = Mathf.Abs(ringAreas[i]);
                 if (absArea > maxAbsArea) { maxAbsArea = absArea; outerLoopIndex = i; }
                 Debug.Log($"[EzySlice Modified - Capping] Cleaned loop[{i}] area={ringAreas[i]} verts={rings[i].Count}");
             }

             if (outerLoopIndex == -1) { Debug.LogError("[EzySlice Modified - Capping] Could not identify outer loop!"); return null; }

             bool flipOrientation = (ringAreas[outerLoopIndex] < 0);
             Debug.Log($"[EzySlice Modified - Capping] Outer loop index: {outerLoopIndex}. Flip Orientation Needed: {flipOrientation}");

             // 4. Tessellate using LibTessDotNet
             var tess = new LT.Tess { NoEmptyPolygons = true };
             int addedContours = 0;
             for (int i = 0; i < nLoops; i++) {
                 var ring = rings[i];
                 bool isOuter = (i == outerLoopIndex);
                 float area = ringAreas[i];
                 bool shouldBeCCW = isOuter ? !flipOrientation : flipOrientation;

                 bool reversed = false;
                 if (shouldBeCCW && area < 0) { ring.Reverse(); reversed = true; area = -area; } // Update area sign
                 else if (!shouldBeCCW && area > 0) { ring.Reverse(); reversed = true; area = -area; } // Update area sign

                 // Pre-Tessellation Duplication Check
                 bool hasDuplicates = false;
                 for (int k = 0; k < ring.Count; k++) {
                     if ((ring[k] - ring[(k + 1) % ring.Count]).sqrMagnitude < 1e-12f) {
                         Debug.LogError($"[EzySlice Modified - Capping] Duplicate consecutive point detected in loop {i} before tessellation at index {k}: {ring[k]}");
                         hasDuplicates = true; break;
                     }
                 }
                 if(hasDuplicates) { Debug.LogError($"Skipping AddContour for loop {i} due to duplicate points."); continue; } // Skip adding bad contour


                 var contourVertices = new LT.ContourVertex[ring.Count];
                 for (int k = 0; k < ring.Count; k++)
                     contourVertices[k].Position = new LT.Vec3(ring[k].x, ring[k].y, 0);

                 try {
                     tess.AddContour(contourVertices);
                     addedContours++;
                     Debug.Log($"[EzySlice Modified - Capping] Added loop {i} as {(isOuter ? "OUTER" : "HOLE")}. Verts={ring.Count}. Reversed: {reversed}. Final Area Sign: {(area > 0 ? "+" : "-")}");
                 } catch (System.Exception e) {
                      Debug.LogError($"[EzySlice Modified - Capping] LibTessDotNet AddContour FAILED for loop {i}: {e.Message}\nLoop Verts:\n{string.Join("\n", ring.Select(p => p.ToString("F6")))}");
                 }
             }
             if (addedContours == 0) { Debug.LogError("[EzySlice Modified - Capping] No contours were successfully added to the tessellator!"); return null; }


             try { tess.Tessellate(LT.WindingRule.NonZero, LT.ElementType.Polygons, 3); }
             catch (System.Exception e) { Debug.LogError($"[EzySlice Modified - Capping] LibTessDotNet Tessellate FAILED: {e.Message}\n{e.StackTrace}"); return null; }
             Debug.Log($"[EzySlice Modified - Capping] Tess pass -> verts={tess.Vertices?.Length ?? 0}, elements={tess.ElementCount}");

             if (tess.ElementCount == 0 || tess.Vertices == null || tess.Vertices.Length < 3) { Debug.LogWarning("[EzySlice Modified - Capping] Tessellation produced no elements."); return null; }

             // 5. Generate Cap Triangles
             var capTris = new List<Triangle>(tess.ElementCount);
             var tessVerts = tess.Vertices;
             var tessElems = tess.Elements;
             Vector3 capN = planeNormal;
             for (int e = 0; e < tess.ElementCount; e++) {
                 int ia_tess_idx = tessElems[e * 3 + 0], ib_tess_idx = tessElems[e * 3 + 1], ic_tess_idx = tessElems[e * 3 + 2];
                 if (ia_tess_idx >= tessVerts.Length || ib_tess_idx >= tessVerts.Length || ic_tess_idx >= tessVerts.Length) { Debug.LogError($"Tessellation index out of bounds: {ia_tess_idx}, {ib_tess_idx}, {ic_tess_idx} / {tessVerts.Length}"); continue; }
                 Vector2 pA2D = new Vector2(tessVerts[ia_tess_idx].Position.X, tessVerts[ia_tess_idx].Position.Y);
                 Vector2 pB2D = new Vector2(tessVerts[ib_tess_idx].Position.X, tessVerts[ib_tess_idx].Position.Y);
                 Vector2 pC2D = new Vector2(tessVerts[ic_tess_idx].Position.X, tessVerts[ic_tess_idx].Position.Y);
                 Vector3 pA3D = planeOrigin + u * pA2D.x + v * pA2D.y;
                 Vector3 pB3D = planeOrigin + u * pB2D.x + v * pB2D.y;
                 Vector3 pC3D = planeOrigin + u * pC2D.x + v * pC2D.y;
                 Triangle tri = new Triangle(pA3D, pB3D, pC3D);
                 tri.SetUV(region.Map(pA2D), region.Map(pB2D), region.Map(pC2D));
                 tri.SetNormal(capN, capN, capN);
                 Vector4 tangent = new Vector4(u.x, u.y, u.z, 1.0f);
                 tri.SetTangent(tangent, tangent, tangent);
                 capTris.Add(tri);
             }
             Debug.Log($"[EzySlice Modified - Capping] Successfully generated {capTris.Count} cap triangles.");
             return capTris;
        }


        // Helper: Signed Area (robust)
        private static float SignedArea(IList<Vector2> poly) {
            double A = 0;
            if (poly == null || poly.Count < 3) return 0;
            for (int i = 0; i < poly.Count; i++) { var p = poly[i]; var q = poly[(i + 1) % poly.Count]; A += (double)p.x * q.y - (double)q.x * p.y; }
            return (float)(0.5 * A);
         }
        // Helper: Point In Polygon (robust)
        private static bool PointInPoly(Vector2 p, IList<Vector2> poly) {
            if (poly == null || poly.Count < 3) return false;
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++) {
                var pi = poly[i]; var pj = poly[j];
                // Check edge crossing using ray casting algorithm
                if (((pi.y > p.y) != (pj.y > p.y)) && (p.x < (pj.x - pi.x) * (p.y - pi.y) / (pj.y - pi.y + 1e-10f) + pi.x)) { // Added epsilon
                    inside = !inside;
                }
            }
            return inside;
         }

        // Helper: Remove Collinear Points
        private static List<Vector2> RemoveCollinear(List<Vector2> pts, float toleranceSq = 1e-14f) { // Use squared tolerance
             if (pts == null || pts.Count < 3) return pts;
             List<Vector2> output = new List<Vector2>(pts.Count);
             if (pts.Count == 0) return output; // Handle empty input case

             output.Add(pts[0]); // Always add the first point

             for (int i = 1; i < pts.Count; i++) {
                 if (output.Count < 1) { output.Add(pts[i]); continue; } // Safety
                 Vector2 prev = output[output.Count - 1]; // Previous *added* point
                 Vector2 curr = pts[i];
                 Vector2 next = pts[(i + 1) % pts.Count]; // Look ahead

                 // Check for duplicates with previous added point
                 if ((curr - prev).sqrMagnitude < toleranceSq) { continue; } // Skip duplicate

                 // Check for collinearity with previous added point and next point
                 Vector2 prevToCurr = curr - prev;
                 Vector2 currToNext = next - curr;

                 // Only perform check if vectors are reasonably long
                 if (prevToCurr.sqrMagnitude > toleranceSq && currToNext.sqrMagnitude > toleranceSq)
                 {
                     float crossMagSq = Mathf.Pow(prevToCurr.x * currToNext.y - prevToCurr.y * currToNext.x, 2);
                     // Normalize check slightly by dividing by product of squared lengths
                     if (crossMagSq / (prevToCurr.sqrMagnitude * currToNext.sqrMagnitude) > toleranceSq) {
                         output.Add(curr); // Add if not collinear
                     }
                 } else { output.Add(curr); } // Add if vectors are tiny (treat as non-collinear)
             }

              // Final check: Is the last point collinear with the second-to-last and the first?
             if (output.Count >= 3) {
                 Vector2 secondLast = output[output.Count - 2];
                 Vector2 last = output[output.Count - 1];
                 Vector2 first = output[0];
                 Vector2 secondLastToLast = last - secondLast;
                 Vector2 lastToFirst = first - last;

                 if (secondLastToLast.sqrMagnitude > toleranceSq && lastToFirst.sqrMagnitude > toleranceSq) {
                     float crossMagSq = Mathf.Pow(secondLastToLast.x * lastToFirst.y - secondLastToLast.y * lastToFirst.x, 2);
                     if (crossMagSq / (secondLastToLast.sqrMagnitude * lastToFirst.sqrMagnitude) < toleranceSq) {
                         output.RemoveAt(output.Count - 1); // Remove last if collinear
                     }
                 }
             }

              // Final check to remove potential start/end duplicates
             if (output.Count >= 2 && (output[0] - output[output.Count - 1]).sqrMagnitude < toleranceSq) {
                 output.RemoveAt(output.Count - 1);
             }

             return output.Count >= 3 ? output : pts; // Return original if cleaning made it invalid
         }

        // Helper: Check if polygon is simple (no self-intersections) - Basic Check
        private static bool IsSimplePolygon(List<int> loop, List<Vector2> pts2D) // Changed Dictionary to List
        {
            if (loop == null || loop.Count < 3) return false;
            for(int i = 0; i < loop.Count; ++i)
            {
                int currentIdx = loop[i];
                int nextIdx = loop[(i + 1) % loop.Count];
                if(currentIdx == nextIdx) { Debug.LogWarning($"Loop not simple: Duplicate consecutive vertex index {currentIdx} @ {i}."); return false; }
                 // Check indices against list bounds
                 if (currentIdx >= 0 && currentIdx < pts2D.Count && nextIdx >= 0 && nextIdx < pts2D.Count) {
                     if ((pts2D[currentIdx] - pts2D[nextIdx]).sqrMagnitude < 1e-12f) { Debug.LogWarning($"Loop not simple: Consecutive points {currentIdx} & {nextIdx} @ {i} are too close."); return false; }
                 } else { Debug.LogError($"IsSimplePolygon: Invalid index {currentIdx} or {nextIdx} vs count {pts2D.Count}"); return false;} // Data inconsistency
            }
            // TODO: Implement a proper segment intersection check for full simplicity validation if needed
            return true;
        }


        // --- CreateFrom (Passes cap tris to CreateHull) ---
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


        // --- Simplified CreateHull ---
        private static Mesh CreateHull(SlicedSubmesh[] meshes, int totalOriginalTris, List<Triangle> customCap, int crossIndexHint, bool isUpper) {
             int capTriCount = customCap != null ? customCap.Count : 0;
             if (totalOriginalTris <= 0 && capTriCount <= 0) { Debug.LogWarning($"[CreateHull {(isUpper ? "Upper" : "Lower")}] No geometry. Returning null."); return null; }

             Mesh newMesh = new Mesh();
             if ((totalOriginalTris + capTriCount) * 3 > 65535) { newMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; }

             bool hasUV = capTriCount > 0, hasNormal = capTriCount > 0, hasTangent = capTriCount > 0;
             if (!hasUV || !hasNormal || !hasTangent) {
                 for (int i = 0; i < meshes.Length; ++i) {
                     bool contributes = meshes[i] != null && (isUpper ? meshes[i].upperHull.Count > 0 : meshes[i].lowerHull.Count > 0);
                     if (contributes) {
                         if (!hasUV) hasUV = meshes[i].hasUV;
                         if (!hasNormal) hasNormal = meshes[i].hasNormal;
                         if (!hasTangent) hasTangent = meshes[i].hasTangent;
                         if (hasUV && hasNormal && hasTangent) break;
                     }
                 }
             }
             Debug.Log($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Attributes: UV={hasUV}, Norm={hasNormal}, Tan={hasTangent}");

             int totalVertsEstimate = (totalOriginalTris + capTriCount) * 3;
             List<Vector3> vertices = new List<Vector3>(totalVertsEstimate);
             List<Vector2> uvs = hasUV ? new List<Vector2>(totalVertsEstimate) : null;
             List<Vector3> normals = hasNormal ? new List<Vector3>(totalVertsEstimate) : null;
             List<Vector4> tangents = hasTangent ? new List<Vector4>(totalVertsEstimate) : null;
             List<int> originalIndices = new List<int>(totalOriginalTris * 3);
             List<int> capIndices = new List<int>(capTriCount * 3);

             // 1. Add Original Geometry Triangles -> Submesh 0
             for (int submesh = 0; submesh < meshes.Length; submesh++) {
                 if (meshes[submesh] == null) continue;
                 List<Triangle> hull = isUpper ? meshes[submesh].upperHull : meshes[submesh].lowerHull;
                 foreach(var tri in hull) {
                     int i0=vertices.Count, i1=vertices.Count+1, i2=vertices.Count+2;
                     vertices.Add(tri.positionA); vertices.Add(tri.positionB); vertices.Add(tri.positionC);
                     // Add attributes or defaults if needed, only if the list exists
                     if (uvs != null) uvs.AddRange(hasUV ? new [] {tri.uvA, tri.uvB, tri.uvC} : new [] {Vector2.zero, Vector2.zero, Vector2.zero});
                     if (normals != null) normals.AddRange(hasNormal ? new [] {tri.normalA, tri.normalB, tri.normalC} : new [] {Vector3.up, Vector3.up, Vector3.up});
                     if (tangents != null) tangents.AddRange(hasTangent ? new [] {tri.tangentA, tri.tangentB, tri.tangentC} : new [] {new Vector4(1,0,0,1), new Vector4(1,0,0,1), new Vector4(1,0,0,1)});
                     originalIndices.Add(i0); originalIndices.Add(i1); originalIndices.Add(i2);
                 }
             }
             Debug.Log($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Added {originalIndices.Count / 3} original triangles.");

             // 2. Add Custom Cap Geometry Triangles -> Submesh 1 (if cap exists)
             if (customCap != null && capTriCount > 0) {
                 foreach(var tri in customCap) {
                     int i0=vertices.Count, i1=vertices.Count+1, i2=vertices.Count+2;
                     vertices.Add(tri.positionA); vertices.Add(tri.positionB); vertices.Add(tri.positionC);
                     if (uvs != null) uvs.AddRange(new [] {tri.uvA, tri.uvB, tri.uvC}); // Cap always provides UVs
                     Vector3 nA = isUpper ? -tri.normalA : tri.normalA, nB = isUpper ? -tri.normalB : tri.normalB, nC = isUpper ? -tri.normalC : tri.normalC;
                     if (normals != null) normals.AddRange(new [] {nA, nB, nC}); // Cap always provides normals
                     if (tangents != null) tangents.AddRange(new [] {tri.tangentA, tri.tangentB, tri.tangentC}); // Cap always provides tangents

                     if (isUpper) { capIndices.Add(i0); capIndices.Add(i1); capIndices.Add(i2); }
                     else { capIndices.Add(i0); capIndices.Add(i2); capIndices.Add(i1); } // Reverse winding
                 }
                 Debug.Log($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Added {capIndices.Count / 3} cap triangles.");
             } else { Debug.Log($"[CreateHull {(isUpper ? "Upper" : "Lower")}] No cap triangles to add."); }

             // Finalize Mesh structure
             newMesh.SetVertices(vertices);
             if (uvs != null && uvs.Count == vertices.Count) newMesh.SetUVs(0, uvs); else if (uvs != null) Debug.LogError($"UV count ({uvs.Count}) != vert count ({vertices.Count})!");
             if (normals != null && normals.Count == vertices.Count) newMesh.SetNormals(normals); else if (normals != null) Debug.LogError($"Normal count ({normals.Count}) != vert count ({vertices.Count})!");
             if (tangents != null && tangents.Count == vertices.Count) newMesh.SetTangents(tangents); else if (tangents != null) Debug.LogError($"Tangent count ({tangents.Count}) != vert count ({vertices.Count})!");

             bool hasOriginalGeom = originalIndices.Count > 0;
             bool hasCapGeom = capIndices.Count > 0;

             if (hasOriginalGeom && hasCapGeom) {
                 newMesh.subMeshCount = 2;
                 newMesh.SetTriangles(originalIndices.ToArray(), 0, false);
                 newMesh.SetTriangles(capIndices.ToArray(), 1, false);
             } else if (hasOriginalGeom) {
                 newMesh.subMeshCount = 1;
                 newMesh.SetTriangles(originalIndices.ToArray(), 0, false);
             } else if (hasCapGeom) {
                 newMesh.subMeshCount = 1;
                 newMesh.SetTriangles(capIndices.ToArray(), 0, false);
                 Debug.LogWarning($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Mesh contains only cap geometry.");
             } else { Debug.LogError($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Mesh has NO geometry!"); return null; }

             newMesh.RecalculateBounds();
             Debug.Log($"[CreateHull {(isUpper ? "Upper" : "Lower")}] Finalized hull. Verts={newMesh.vertexCount}, Submeshes={newMesh.subMeshCount}");
             return newMesh;
        }

    } // End Slicer Class
} // End Namespace