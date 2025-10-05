using UnityEngine;
using System.IO;
using Dummiesman; // Runtime OBJ Importer namespace

public class RuntimeCtScanLoader : MonoBehaviour
{
    [Header("Paths")]
    public string editorModelsFolder = "Editor_CT_Models";
    public string buildModelsFolder = "Build_CT_Models";
    public string androidModelsFolder = "Android_CT_Models";
    public string componentsPrefabPath = "Prefab/CT Scan Components"; // must be in Resources folder

    private GameObject componentsPrefab;
    private GameObject sceneParent;
    private string loadedResultsText = "";

    void Start()
    {
        Debug.Log("🚀 RuntimeCtScanLoader starting...");

        componentsPrefab = Resources.Load<GameObject>(componentsPrefabPath);
        Debug.Log(componentsPrefab != null 
            ? $"✅ Loaded prefab at Resources/{componentsPrefabPath}" 
            : $"❌ Could not find prefab at Resources/{componentsPrefabPath}");

        // Ensure CT_Model root exists
        sceneParent = GameObject.Find("CT_Model");
        if (sceneParent == null)
        {
            sceneParent = new GameObject("CT_Model");
            Debug.Log("🆕 Created new CT_Model parent object");
        }
        else
        {
            Debug.Log("📂 Found existing CT_Model parent object");
        }

        // ✅ Resolve models folder depending on platform
        string fullPath = ResolveModelsPath();
        Debug.Log($"🔍 Looking for CT models in: {fullPath}");

        // ✅ Read text results (if file exists)
        ReadResultsFile(fullPath);

        // ✅ Load all OBJ models in folder
        if (Directory.Exists(fullPath))
        {
            string[] files = Directory.GetFiles(fullPath, "*.obj");
            Debug.Log($"📂 Found {files.Length} OBJ file(s) in {fullPath}");

            foreach (string file in files)
            {
                Debug.Log($"➡️ Processing file: {file}");
                LoadCtModel(file);
            }

            // CRITICAL STEP: CALL THE ORGAN LIBRARY MANAGER
            OrganLibraryManager libManager = FindObjectOfType<OrganLibraryManager>();
            if (libManager != null)
            {
                // This call triggers the creation of the 'My Models' content
                libManager.PopulateUIFromRuntimeLoadDirect();
            }
        }
        else
        {
            Debug.LogWarning($"⚠️ Models folder not found: {fullPath}");
        }
    }

    // ------------------------------------------------------------
    // ✅ Function: Load CT Model from .obj file
    // ------------------------------------------------------------
    private void LoadCtModel(string filePath)
    {
        Debug.Log($"📥 Importing {Path.GetFileName(filePath)}...");

        GameObject imported = new OBJLoader().Load(filePath);
        if (imported == null)
        {
            Debug.LogError("❌ Failed to import OBJ file.");
            return;
        }

        MeshFilter[] meshFilters = imported.GetComponentsInChildren<MeshFilter>();
        if (meshFilters.Length == 0)
        {
            Debug.LogError("❌ No meshes found in imported OBJ.");
            Destroy(imported);
            return;
        }

        foreach (var mf in meshFilters)
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;

            string objectName = $"{Path.GetFileNameWithoutExtension(filePath)}_{mf.name}";
            objectName = objectName.Replace("(Clone)", "").Replace("_default", ""); //Clean name
            CTObjectManager.Instance.SpawnCTObject(objectName, mesh);

            Debug.Log($"✅ Created runtime CT submesh: {objectName}");
        }

        Destroy(imported);
        Debug.Log($"✅ Finished importing OBJ: {Path.GetFileNameWithoutExtension(filePath)}");
    }

    // ------------------------------------------------------------
    // ✅ Function: Reads text results from classifier_results.json
    // ------------------------------------------------------------
    private void ReadResultsFile(string folderPath)
    {
        string resultsPath = Path.Combine(folderPath, "classifier_results.json");

        if (File.Exists(resultsPath))
        {
            loadedResultsText = File.ReadAllText(resultsPath);
            ResultsManager.Instance.DisplayResults(loadedResultsText);
            Debug.Log($"📖 Loaded results.txt contents:\n{loadedResultsText}");
        }
        else
        {
            Debug.LogWarning($"⚠️ No results.txt found in {folderPath}");
        }
    }

    // ------------------------------------------------------------
    // ✅ Function: Determine correct models folder by platform
    // ------------------------------------------------------------
    private string ResolveModelsPath()
    {
    #if UNITY_EDITOR
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", editorModelsFolder));
    #elif UNITY_STANDALONE
        string buildRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string fullPath = Path.Combine(buildRoot, buildModelsFolder);
    #elif UNITY_ANDROID
        string fullPath = Path.Combine("/storage/emulated/0", androidModelsFolder);
    #else
        string fullPath = Application.dataPath;
    #endif

        Debug.Log($"🔍 Looking for models at: {fullPath}, Exists? {Directory.Exists(fullPath)}");
        return fullPath;
    }
}
