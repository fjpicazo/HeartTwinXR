using UnityEngine;
using System.IO;
using System.Collections.Generic;
using Dummiesman;

public class RuntimeCtScanLoader : MonoBehaviour
{
    [Header("Paths")]
    public string editorModelsFolder = "Editor_CT_Models";
    public string buildModelsFolder = "Build_CT_Models";
    public string androidModelsFolder = "Android_CT_Models";

    private GameObject sceneParent;
    private string loadedResultsText = "";
    public OrganLibraryData runtimeLibrary { get; private set; }

    void Start()
    {
        Debug.Log("🚀 RuntimeCtScanLoader starting...");

        // Ensure CT_Model root exists
        sceneParent = GameObject.Find("CT_Model");
        if (sceneParent == null)
        {
            sceneParent = new GameObject("CT_Model");
            Debug.Log("🆕 Created new CT_Model parent object");
        }

        string fullPath = ResolveModelsPath();
        Debug.Log($"🔍 Looking for CT models in: {fullPath}");

        // ✅ Build dynamic organ groups from subfolders
        BuildRuntimeOrganLibrary(fullPath);
    }

    // --------------------------------------------------------------------
    // ✅ Organ Library Builder (recursively adds each subfolder)
    // --------------------------------------------------------------------
    public void BuildRuntimeOrganLibrary(string rootFolder)
    {
        string[] subfolders = Directory.GetDirectories(rootFolder);
        if (subfolders.Length == 0)
        {
            Debug.LogWarning($"⚠️ No organ subfolders found in {rootFolder}");
            return;
        }

        runtimeLibrary = ScriptableObject.CreateInstance<OrganLibraryData>();
        runtimeLibrary.organs = new List<OrganGroupData>();

        foreach (string folder in subfolders)
        {
            string organName = Path.GetFileName(folder);
            OrganGroupData group = new OrganGroupData
            {
                organName = organName,
                parts = new List<OrganPartData>(),
                usesObjFiles = true,  // Runtime groups always use .obj files
                isCreatedAtRuntime = true,
                folderPath = folder  // Set folderPath for runtime groups (used for materials/classifiers)
            };

            string[] objs = Directory.GetFiles(folder, "*.obj");
            foreach (string objFile in objs)
            {
                group.parts.Add(new OrganPartData
                {
                    organPartName = Path.GetFileNameWithoutExtension(objFile),
                    filePath = objFile
                });
            }

            runtimeLibrary.organs.Add(group);
        }

        Debug.Log($"✅ Built runtime library with {runtimeLibrary.organs.Count} groups.");
        FindObjectOfType<OrganLibraryManager>()?.PopulateUI(runtimeLibrary);
    }

    // --------------------------------------------------------------------
    // ✅ Load individual model file
    // --------------------------------------------------------------------
    public int LoadCtModel(string filePath)
    {
        string resolvedPath = filePath;

        if (StreamingAssetExtractor.TryEnsureStreamingFile(filePath, out string persistentPath))
        {
            resolvedPath = persistentPath;
        }

        if (!File.Exists(resolvedPath))
        {
            Debug.LogWarning($"⚠️ File not found: {resolvedPath}");
            return -1;
        }

        Debug.Log($"📥 Importing {Path.GetFileName(resolvedPath)}...");
        GameObject imported = new OBJLoader().Load(resolvedPath);

        if (imported == null)
        {
            Debug.LogError("❌ Failed to import OBJ file.");
            return -1;
        }

        MeshFilter mf = imported.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogError("❌ No mesh found in imported OBJ.");
            Destroy(imported);
            return -1;
        }

        // Extract mesh from imported GameObject
        // The mesh vertices are in local space relative to the imported GameObject
        // The group centering system in CTObjectManager will handle positioning
        Mesh mesh = mf.sharedMesh;
        string name = Path.GetFileNameWithoutExtension(resolvedPath);
        
        int id = CTObjectManager.Instance.SpawnCTObject(name, mesh, null, Path.GetDirectoryName(resolvedPath));

        Destroy(imported);
        Debug.Log($"✅ Spawned runtime object: {name}");
        return id;
    }


    // --------------------------------------------------------------------
    // ✅ Path resolver
    // --------------------------------------------------------------------
    private string ResolveModelsPath()
    {
#if UNITY_EDITOR
        string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", editorModelsFolder));
#elif UNITY_STANDALONE
        string buildRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string fullPath = Path.Combine(buildRoot, buildModelsFolder);
#elif UNITY_ANDROID
        string fullPath = Path.Combine(Application.persistentDataPath, androidModelsFolder);
#else
        string fullPath = Application.dataPath;
#endif
        //Ensure folder exists (safe even if it already exists)
        if (!Directory.Exists(fullPath))
        {
            Directory.CreateDirectory(fullPath);
        }
        Debug.Log($"🔍 Looking for models at: {fullPath}, Exists? {Directory.Exists(fullPath)}");
        return fullPath;
    }
    
    // Add to RuntimeCtScanLoader
    public bool TryReadResultsForFolder(string folderPath, out string json)
    {
        json = null;
        if (string.IsNullOrEmpty(folderPath)) return false;

        string resultsPath = Path.Combine(folderPath, "classifier_results.json");

        if (!File.Exists(resultsPath))
        {
            if (StreamingAssetExtractor.TryEnsureStreamingFile(resultsPath, out string persistentResultsPath))
            {
                resultsPath = persistentResultsPath;
            }
        }

        if (!File.Exists(resultsPath)) return false;

        json = File.ReadAllText(resultsPath);
        return !string.IsNullOrEmpty(json);
    }

    public void ShowFolderResultsIfAny(string folderPath, string folderDisplayName = null)
    {
        if (TryReadResultsForFolder(folderPath, out var json))
        {
            string display = string.IsNullOrEmpty(folderDisplayName)
                ? Path.GetFileName(folderPath)
                : folderDisplayName;

            ResultsManager.Instance?.DisplayResults(display, json);
        }
    }

}
