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
        Debug.Log("RuntimeCtScanLoader starting...");

        // Load references from Resources
        autoMaterial = Resources.Load<Material>(materialPath);
        Debug.Log(autoMaterial != null 
            ? $"Loaded material at Resources/{materialPath}" 
            : $"Could not find material at Resources/{materialPath}");

        componentsPrefab = Resources.Load<GameObject>(componentsPrefabPath);
        Debug.Log(componentsPrefab != null 
            ? $"Loaded prefab at Resources/{componentsPrefabPath}" 
            : $"Could not find prefab at Resources/{componentsPrefabPath}");

        // Ensure CT_Model root exists
        sceneParent = GameObject.Find("CT_Model");
        if (sceneParent == null)
        {
            sceneParent = new GameObject("CT_Model");
            Debug.Log("Created new CT_Model parent object");
        }
        else
        {
            Debug.Log("Found existing CT_Model parent object");
        }

        // Resolve models folder depending on platform
        string fullPath = ResolveModelsPath();
        Debug.Log($"Looking for CT models in: {fullPath}");

        // Load all OBJ models in folder
        if (Directory.Exists(fullPath))
        {
            string[] files = Directory.GetFiles(fullPath, "*.obj");
            Debug.Log($"Found {files.Length} OBJ file(s) in {fullPath}");

            foreach (string file in files)
            {
                Debug.Log($"Processing file: {file}");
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
            Debug.LogWarning($"Models folder not found: {fullPath}");
        }
    }

    private void LoadCtModel(string filePath)
    {
        Debug.Log($"Importing {Path.GetFileName(filePath)}...");

        // Import OBJ at runtime
        GameObject imported = new OBJLoader().Load(filePath);

        if (imported == null)
        {
            Debug.LogError("Failed to import OBJ file.");
            return;
        }

        // Find all meshes in the imported object
        MeshFilter[] meshFilters = imported.GetComponentsInChildren<MeshFilter>();
        if (meshFilters.Length == 0)
        {
            Debug.LogError("No meshes found in imported OBJ.");
            Destroy(imported);
            return;
        }

        foreach (var mf in meshFilters)
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;

            string objectName = $"{Path.GetFileNameWithoutExtension(filePath)}_{mf.name}";
            CTObjectManager.Instance.SpawnCTObject(objectName, mesh, autoMaterial);

            Debug.Log($"Created runtime CT submesh: {objectName}");
        }

        // Cleanup wrapper
        Destroy(imported);

        Debug.Log($"Finished importing OBJ: {Path.GetFileNameWithoutExtension(filePath)}");
    }


    private string ResolveModelsPath()
    {
#if UNITY_EDITOR
        // In Editor, looks at editormodelsfolder dirctory beside Unity Folder
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", editorModelsFolder));
#elif UNITY_STANDALONE
        // In PC builds, look beside the .exe
        string buildRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        return Path.Combine(buildRoot, buildModelsFolder);
#elif UNITY_ANDROID
        // On Quest standalone, load from external storage
        return Path.Combine("/storage/emulated/0", androidModelsFolder);
#else
        return Application.dataPath;
        #endif
    }
}