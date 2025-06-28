using UnityEngine;
using UnityEditor;
using System.IO;

public class AutoAssignMaterial : AssetPostprocessor
{
    private static Material autoMaterial;

    static void OnPostprocessAllAssets(
        string[] importedAssets,
        string[] deletedAssets,
        string[] movedAssets,
        string[] movedFromAssetPaths)
    {
        string targetFolder = "assets/ct_model/"; // normalized lowercase path

        foreach (string assetPathRaw in importedAssets)
        {
            string assetPath = assetPathRaw.Replace("\\", "/").ToLower();

            if (!assetPath.StartsWith(targetFolder) ||
                !(assetPath.EndsWith(".fbx") || assetPath.EndsWith(".obj")))
                continue;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPathRaw);
            if (prefab == null) continue;

            // Load the material
            if (autoMaterial == null)
            {
                autoMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/CT_Material_Opaque.mat");
            }

            if (autoMaterial == null)
            {
                Debug.LogWarning("❌ AutoAssignMaterial: Could not find material at Assets/Materials/CT_Material_Opaque.mat");
                return;
            }

            // Defer scene instantiation until after asset import completes
            EditorApplication.delayCall += () =>
            {
                GameObject sceneParent = GameObject.Find("CT_Model");
                if (sceneParent == null)
                {
                    sceneParent = new GameObject("CT_Model");
                }

                GameObject instanceInScene = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instanceInScene.transform.SetParent(sceneParent.transform, worldPositionStays: false);
                instanceInScene.transform.localPosition = Vector3.zero;

                Renderer[] renderers = instanceInScene.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers)
                {
                    r.sharedMaterial = autoMaterial;
                }

                Debug.Log($"✅ Instantiated and applied material to {instanceInScene.name} under 'CT_Model'");
            };
        }
    }
}
