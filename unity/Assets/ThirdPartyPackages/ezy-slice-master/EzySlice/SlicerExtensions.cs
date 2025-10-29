using System.Collections;
using UnityEngine;

namespace EzySlice {
    /**
     * Define Extension methods for easy access to slicer functionality
     */
    public static class SlicerExtensions {

        /**
         * SlicedHull Return functions and appropriate overrides!
         */
        public static SlicedHull Slice(this GameObject obj, Plane pl, Material crossSectionMaterial = null) {
            return Slice(obj, pl, new TextureRegion(0.0f, 0.0f, 1.0f, 1.0f), crossSectionMaterial);
        }

        public static SlicedHull Slice(this GameObject obj, Vector3 position, Vector3 direction, Material crossSectionMaterial = null) {
            return Slice(obj, position, direction, new TextureRegion(0.0f, 0.0f, 1.0f, 1.0f), crossSectionMaterial);
        }

        public static SlicedHull Slice(this GameObject obj, Vector3 position, Vector3 direction, TextureRegion textureRegion, Material crossSectionMaterial = null) {
            Plane cuttingPlane = new Plane();

            Matrix4x4 mat = obj.transform.worldToLocalMatrix;
            Matrix4x4 transpose = mat.transpose;
            Matrix4x4 inv = transpose.inverse;

            Vector3 refUp = inv.MultiplyVector(direction).normalized;
            Vector3 refPt = obj.transform.InverseTransformPoint(position);

            cuttingPlane.Compute(refPt, refUp);

            return Slice(obj, cuttingPlane, textureRegion, crossSectionMaterial);
        }

        public static SlicedHull Slice(this GameObject obj, Plane pl, TextureRegion textureRegion, Material crossSectionMaterial = null) {
            return Slicer.Slice(obj, pl, textureRegion, crossSectionMaterial);
        }

        /**
         * These functions (and overrides) will return the final instantiated GameObjects types
         */
        public static GameObject[] SliceInstantiate(this GameObject obj, Plane pl) {
            return SliceInstantiate(obj, pl, new TextureRegion(0.0f, 0.0f, 1.0f, 1.0f));
        }

        public static GameObject[] SliceInstantiate(this GameObject obj, Vector3 position, Vector3 direction) {
            return SliceInstantiate(obj, position, direction, null);
        }

        public static GameObject[] SliceInstantiate(this GameObject obj, Vector3 position, Vector3 direction, Material crossSectionMat) {
            return SliceInstantiate(obj, position, direction, new TextureRegion(0.0f, 0.0f, 1.0f, 1.0f), crossSectionMat);
        }

        public static GameObject[] SliceInstantiate(this GameObject obj, Vector3 position, Vector3 direction, TextureRegion cuttingRegion, Material crossSectionMaterial = null) {
            EzySlice.Plane cuttingPlane = new EzySlice.Plane();

            Matrix4x4 mat = obj.transform.worldToLocalMatrix;
            Matrix4x4 transpose = mat.transpose;
            Matrix4x4 inv = transpose.inverse;

            Vector3 refUp = inv.MultiplyVector(direction).normalized;
            Vector3 refPt = obj.transform.InverseTransformPoint(position);

            cuttingPlane.Compute(refPt, refUp);

            return SliceInstantiate(obj, cuttingPlane, cuttingRegion, crossSectionMaterial);
        }

        public static GameObject[] SliceInstantiate(this GameObject obj, Plane pl, TextureRegion cuttingRegion, Material crossSectionMaterial = null) {
            SlicedHull slice = Slicer.Slice(obj, pl, cuttingRegion, crossSectionMaterial);

            if (slice == null) {
                return null;
            }

            GameObject upperHull = slice.CreateUpperHull(obj, crossSectionMaterial);
            GameObject lowerHull = slice.CreateLowerHull(obj, crossSectionMaterial);

            // Apply original materials and assign cap material to submesh 1
            if (upperHull != null) ApplyInheritedMaterials(obj, upperHull, crossSectionMaterial);
            if (lowerHull != null) ApplyInheritedMaterials(obj, lowerHull, crossSectionMaterial);

            if (upperHull != null && lowerHull != null) {
                return new GameObject[] { upperHull, lowerHull };
            }

            if (upperHull != null) {
                return new GameObject[] { upperHull };
            }

            if (lowerHull != null) {
                return new GameObject[] { lowerHull };
            }

            return null;
        }

        /// <summary>
        /// Copies the source renderer's materials to the sliced piece and ensures the cap submesh (index 1)
        /// uses the provided cap material (or sensible fallback if null).
        /// </summary>
        private static void ApplyInheritedMaterials(GameObject source, GameObject sliceGO, Material capMaterialOrNull) {
            if (source == null || sliceGO == null) return;

            var srcR = source.GetComponent<MeshRenderer>();
            var dstR = sliceGO.GetComponent<MeshRenderer>();
            var dstF = sliceGO.GetComponent<MeshFilter>();
            if (srcR == null || dstR == null || dstF == null || dstF.sharedMesh == null) return;

            var src = srcR.sharedMaterials ?? System.Array.Empty<Material>();
            // Ensure at least 2 submeshes: original (0) + caps (1)
            int outSubmeshCount = Mathf.Max(dstF.sharedMesh.subMeshCount, 2);
            var mats = new Material[outSubmeshCount];

            // Copy/extend original materials
            for (int i = 0; i < outSubmeshCount; i++) {
                mats[i] = (i < src.Length) ? src[i] : (src.Length > 0 ? src[src.Length - 1] : null);
            }

            // Assign cap material to submesh 1 (if present)
            if (outSubmeshCount >= 2) {
                if (capMaterialOrNull != null) {
                    mats[1] = capMaterialOrNull;
                } else {
                    // Fallback: if source had >=2 materials, use its 2nd for caps; else leave as-is
                    if (src.Length >= 2) mats[1] = src[1];
                }
            }

            dstR.sharedMaterials = mats;
        }
    }
}
