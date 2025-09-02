using UnityEngine;
using System.IO;
using Dummiesman; // Runtime OBJ Importer namespace

public class RuntimeCtScanLoader : MonoBehaviour
{
    [Header("Paths")]
    public string modelsFolder = "CT_Models"; // relative to Application.dataPath or StreamingAssets
    public string componentsPrefabPath = "Prefab/CT Scan Components"; // must be in Resources folder
    public string materialPath = "Materials/CT_Material_Opaque"; // must be in Resources folder

    private Material autoMaterial;
    private GameObject componentsPrefab;
    private GameObject sceneParent;

    void Start()
    {
        // Load references from Resources
        autoMaterial = Resources.Load<Material>(materialPath);
        componentsPrefab = Resources.Load<GameObject>(componentsPrefabPath);

        if (autoMaterial == null)
            Debug.LogError($"❌ Could not find material at Resources/{materialPath}");
        if (componentsPrefab == null)
            Debug.LogError($"❌ Could not find prefab at Resources/{componentsPrefabPath}");

        // Ensure CT_Model root exists
        sceneParent = GameObject.Find("CT_Model");
        if (sceneParent == null)
            sceneParent = new GameObject("CT_Model");

        // Load all OBJ models in folder
        string fullPath = Path.Combine(Application.streamingAssetsPath, modelsFolder);
        if (Directory.Exists(fullPath))
        {
            foreach (string file in Directory.GetFiles(fullPath, "*.obj"))
            {
                LoadCtModel(file);
            }
        }
        else
        {
            Debug.LogWarning($"⚠️ Models folder not found: {fullPath}");
        }
    }

    private void LoadCtModel(string filePath)
    {
        Debug.Log($"📥 Importing {Path.GetFileName(filePath)}...");

        // ✅ Import OBJ at runtime
        GameObject imported = new OBJLoader().Load(filePath);

        if (imported == null)
        {
            Debug.LogError("❌ Failed to import OBJ file.");
            return;
        }

        // ✅ Instantiate components prefab
        GameObject componentsInstance = Instantiate(componentsPrefab, sceneParent.transform);
        componentsInstance.name = Path.GetFileNameWithoutExtension(filePath);

        // ✅ Move imported mesh into components prefab
        if (imported.transform.childCount > 0)
        {
            Transform meshChild = imported.transform.GetChild(0);
            meshChild.SetParent(componentsInstance.transform, false);

            // Apply material
            Renderer[] renderers = meshChild.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
                r.sharedMaterial = autoMaterial;

            // Apply collider
            MeshFilter mf = meshChild.GetComponentInChildren<MeshFilter>();
            MeshCollider mc = componentsInstance.GetComponent<MeshCollider>();
            if (mf != null && mc != null)
                mc.sharedMesh = mf.sharedMesh;
        }

        // Cleanup wrapper
        Destroy(imported);

        Debug.Log($"✅ Created runtime CT model: {componentsInstance.name}");
    }
}
