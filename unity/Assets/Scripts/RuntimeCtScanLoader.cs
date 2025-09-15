using UnityEngine;
using System.IO;
using Dummiesman; // Runtime OBJ Importer namespace

public class RuntimeCtScanLoader : MonoBehaviour
{
    [Header("Paths")]
    public string editorModelsFolder = "Editor_CT_Models"; //Folder for streaming assets in editor testing (has to be next to unity folder)
    public string buildModelsFolder = "Build_CT_Models"; // folder for streaming assets beside .exe
    public string androidModelsFolder = "Android_CT_Models"; //folder for streaming assets for Quest builds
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

        // ✅ Resolve models folder depending on platform
        string fullPath = ResolveModelsPath();

        // Load all OBJ models in folder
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
        componentsInstance.tag = "Sliceable";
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


    private string ResolveModelsPath()
    {
#if UNITY_EDITOR
                // 👨‍💻 In Editor, looks at editormodelsfolder dirctory beside Unity Folder
                return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", editorModelsFolder));
#elif UNITY_STANDALONE
                // 💻 In PC builds, look beside the .exe
                string buildRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                return Path.Combine(buildRoot, buildModelsFolder);
#elif UNITY_ANDROID
                // 📱 On Quest standalone, load from external storage
                return Path.Combine("/storage/emulated/0", androidModelsFolder);
#else
        return Application.dataPath;
        #endif
    }
}
