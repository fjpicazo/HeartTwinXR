using System.Threading.Tasks;
using UnityEngine;
using UnityMeshSimplifier;

public static class MeshSimplificationHelper
{
    public static Task<MeshSimplifier> SimplifyMeshAsync(MeshSimplifier simplifier, float quality)
    {

        // 2. Pass the raw data to a new Task for a background thread.
        return Task.Run(() =>
        {
            try
            {
                // This is the heavy work on a separate thread.
                simplifier.SimplifyMesh(quality);

                // 3. Create a new mesh from the simplified data.
                return simplifier;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mesh simplification failed on background thread: {e.Message}");
                return null;
            }
        });
    }
}