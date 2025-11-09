using UnityEngine;

/// <summary>
/// Utility class for calculating mesh bounding boxes and combined bounds for groups of meshes
/// </summary>
public static class MeshBoundsCalculator
{
    /// <summary>
    /// Calculate bounding box from mesh vertices in world space
    /// </summary>
    /// <param name="mesh">The mesh to calculate bounds for</param>
    /// <param name="transform">Transform to apply to vertices (null = use mesh bounds as-is)</param>
    /// <returns>Bounds in world space, or empty bounds if mesh is null or empty</returns>
    public static Bounds CalculateMeshBounds(Mesh mesh, Transform transform = null)
    {
        if (mesh == null || mesh.vertexCount == 0)
        {
            return new Bounds(Vector3.zero, Vector3.zero);
        }

        // Get mesh bounds
        Bounds meshBounds = mesh.bounds;

        if (transform == null)
        {
            return meshBounds;
        }

        // Transform bounds to world space
        Vector3 center = transform.TransformPoint(meshBounds.center);
        Vector3 size = Vector3.Scale(meshBounds.size, transform.lossyScale);
        return new Bounds(center, size);
    }

    /// <summary>
    /// Calculate bounding box from mesh vertices in local space
    /// </summary>
    /// <param name="mesh">The mesh to calculate bounds for</param>
    /// <returns>Bounds in local space, or empty bounds if mesh is null or empty</returns>
    public static Bounds CalculateMeshBoundsLocal(Mesh mesh)
    {
        if (mesh == null || mesh.vertexCount == 0)
        {
            return new Bounds(Vector3.zero, Vector3.zero);
        }

        return mesh.bounds;
    }

    /// <summary>
    /// Combine multiple bounds into a single bounding box
    /// </summary>
    /// <param name="boundsArray">Array of bounds to combine</param>
    /// <returns>Combined bounds, or empty bounds if array is empty</returns>
    public static Bounds CombineBounds(params Bounds[] boundsArray)
    {
        if (boundsArray == null || boundsArray.Length == 0)
        {
            return new Bounds(Vector3.zero, Vector3.zero);
        }

        Bounds combined = boundsArray[0];
        for (int i = 1; i < boundsArray.Length; i++)
        {
            if (boundsArray[i].size != Vector3.zero)
            {
                combined.Encapsulate(boundsArray[i]);
            }
        }

        return combined;
    }

    /// <summary>
    /// Calculate the offset needed to center bounds at a target position
    /// </summary>
    /// <param name="bounds">The bounds to center</param>
    /// <param name="targetPosition">The target center position</param>
    /// <returns>Offset vector to apply to bounds center to move it to target position</returns>
    public static Vector3 CalculateCenterOffset(Bounds bounds, Vector3 targetPosition)
    {
        return targetPosition - bounds.center;
    }

    /// <summary>
    /// Get the back-right-bottom corner of a bounding box
    /// Back-right-bottom corner: maximum X (right), minimum Y (bottom), maximum Z (back)
    /// This represents the back-right location of the bounding rectangle
    /// Note: "Back" uses max Z, which represents the furthest point in the positive Z direction
    /// </summary>
    /// <param name="bounds">The bounds to get the corner from</param>
    /// <returns>Vector3 representing the back-right-bottom corner position</returns>
    public static Vector3 GetBackRightCorner(Bounds bounds)
    {
        // Back = max Z (the furthest point in positive Z direction)
        // Right = max X (the rightmost point)
        // Bottom = min Y (the lowest point)
        return new Vector3(bounds.max.x, bounds.min.y, bounds.max.z);
    }

    /// <summary>
    /// Calculate combined bounds from a list of GameObjects by finding all mesh renderers
    /// </summary>
    /// <param name="objects">List of GameObjects to calculate combined bounds for</param>
    /// <returns>Combined bounds of all mesh renderers in the objects</returns>
    public static Bounds CalculateCombinedBoundsFromObjects(System.Collections.Generic.List<GameObject> objects)
    {
        if (objects == null || objects.Count == 0)
        {
            return new Bounds(Vector3.zero, Vector3.zero);
        }

        Bounds? combinedBounds = null;

        foreach (GameObject obj in objects)
        {
            if (obj == null) continue;

            // Find all mesh renderers in the object and its children
            MeshRenderer[] renderers = obj.GetComponentsInChildren<MeshRenderer>();
            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer.bounds.size != Vector3.zero)
                {
                    if (combinedBounds == null)
                    {
                        combinedBounds = renderer.bounds;
                    }
                    else
                    {
                        Bounds current = combinedBounds.Value;
                        current.Encapsulate(renderer.bounds);
                        combinedBounds = current;
                    }
                }
            }
        }

        return combinedBounds ?? new Bounds(Vector3.zero, Vector3.zero);
    }
}

