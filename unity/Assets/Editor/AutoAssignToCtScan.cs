using UnityEngine;
using UnityEditor;
using System.IO;

public class AutoAssignToCtScan : AssetPostprocessor
{
    private static Material autoMaterial;

    // 🔹 Runs before Unity imports a model
    void OnPreprocessModel()
    {
        var importer = (ModelImporter)assetImporter;
        // Force mesh data to be accessible at runtime
        importer.isReadable = true;
    }

    static void OnPostprocessAllAssets(
        string[] importedAssets,
        string[] deletedAssets,
        string[] movedAssets,
        string[] movedFromAssetPaths)
    {
        string targetFolder = "assets/ct_model/"; // normalized lowercase path
        string ComponentsPrefabPath = "Assets/Resources/Prefab/CT Scan Components.prefab";

        foreach (string assetPathRaw in importedAssets)
        {
            string assetPath = assetPathRaw.Replace("\\", "/").ToLower();

            if (!assetPath.StartsWith(targetFolder) ||
                !(assetPath.EndsWith(".fbx") || assetPath.EndsWith(".obj")))
                continue;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPathRaw);
            if (prefab == null) continue;

            // Load materials and prefab
            autoMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/CT_Material_Opaque.mat");
            GameObject componentsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ComponentsPrefabPath);

            if (autoMaterial == null)
            {
                Debug.LogWarning("❌ AutoAssignMaterial: Could not find material at Assets/Materials/CT_Material_Opaque.mat");
                return;
            }

            EditorApplication.delayCall += () =>
            {
                GameObject sceneParent = GameObject.Find("CT_Model");
                if (sceneParent == null)
                {
                    sceneParent = new GameObject("CT_Model");
                }

                // ✅ Instantiate the imported mesh model and UNPACK it
                GameObject instanceInScene = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                PrefabUtility.UnpackPrefabInstance(instanceInScene, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                instanceInScene.transform.localPosition = Vector3.zero;

                // ✅ Instantiate the components prefab (DO NOT unpack it!)
                GameObject componentsInstance = (GameObject)PrefabUtility.InstantiatePrefab(componentsPrefab);
                componentsInstance.name = prefab.name;
                componentsInstance.transform.SetParent(sceneParent.transform, false);
                componentsInstance.tag = "Sliceable";

                // ✅ Move the mesh inside the components prefab
                if (instanceInScene.transform.childCount > 0)
                {
                    Transform meshChild = instanceInScene.transform.GetChild(0);
                    meshChild.SetParent(componentsInstance.transform, false);

                    // Set material
                    Renderer[] renderers = meshChild.GetComponentsInChildren<Renderer>(true);
                    foreach (var r in renderers)
                        r.sharedMaterial = autoMaterial;

                    // Set collider
                    MeshFilter mf = meshChild.GetComponentInChildren<MeshFilter>();
                    MeshCollider mc = componentsInstance.GetComponent<MeshCollider>();
                    if (mf != null && mc != null)
                    {
                        mc.sharedMesh = mf.sharedMesh;
                    }
                }

                // ✅ Delete wrapper
                GameObject.DestroyImmediate(instanceInScene);

                Debug.Log($"✅ Created: {componentsInstance.name} under CT_Model — prefab connection preserved");
            };
        }
    }
}
