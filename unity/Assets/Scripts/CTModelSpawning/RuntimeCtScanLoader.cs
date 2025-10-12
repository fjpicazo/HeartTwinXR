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

        // Read classifier results (optional)
        ReadResultsFile(fullPath);

        if (!Directory.Exists(fullPath))
        {
            Debug.LogWarning($"⚠️ Models folder not found: {fullPath}");
            return;
        }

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

        // Get the OrganLibraryManager reference
        OrganLibraryManager libManager = FindObjectOfType<OrganLibraryManager>();
        if (libManager == null)
        {
            Debug.LogError("❌ OrganLibraryManager not found in scene.");
            return;
        }

        // Create a temporary runtime OrganLibraryData
        OrganLibraryData runtimeLibrary = ScriptableObject.CreateInstance<OrganLibraryData>();
        runtimeLibrary.organs = new List<OrganGroupData>();

        foreach (string folder in subfolders)
        {
            string organName = Path.GetFileName(folder);
            Debug.Log($"📁 Building organ group: {organName}");

            OrganGroupData group = new OrganGroupData
            {
                organName = organName,
                parts = new List<OrganPartData>()
            };

            // Each OBJ in this folder is a "part"
            string[] objs = Directory.GetFiles(folder, "*.obj");
            foreach (string objFile in objs)
            {
                string partName = Path.GetFileNameWithoutExtension(objFile);
                group.parts.Add(new OrganPartData
                {
                    organPartName = partName,
                    filePath = objFile
                });
            }

            runtimeLibrary.organs.Add(group);
        }

        Debug.Log($"✅ Built runtime library with {runtimeLibrary.organs.Count} groups.");
        libManager.PopulateUI(runtimeLibrary);
    }

    // --------------------------------------------------------------------
    // ✅ Load individual model file
    // --------------------------------------------------------------------
    public int LoadCtModel(string filePath)
    {
        if (!File.Exists(filePath))
        {
            Debug.LogWarning($"⚠️ File not found: {filePath}");
            return -1;
        }

        Debug.Log($"📥 Importing {Path.GetFileName(filePath)}...");
        GameObject imported = new OBJLoader().Load(filePath);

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

        Mesh mesh = mf.sharedMesh;
        string name = Path.GetFileNameWithoutExtension(filePath);
        int id = CTObjectManager.Instance.SpawnCTObject(name, mesh);

        Destroy(imported);
        Debug.Log($"✅ Spawned runtime object: {name}");
        return id;
    }

    // --------------------------------------------------------------------
    // ✅ Read classification results (optional)
    // --------------------------------------------------------------------
    private void ReadResultsFile(string folderPath)
    {
        string resultsPath = Path.Combine(folderPath, "classifier_results.json");
        if (File.Exists(resultsPath))
        {
            loadedResultsText = File.ReadAllText(resultsPath);
            ResultsManager.Instance.DisplayResults(loadedResultsText);
            Debug.Log($"📖 Loaded results file:\n{loadedResultsText}");
        }
        else
        {
            Debug.Log("ℹ️ No classifier results found.");
        }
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
        string fullPath = Path.Combine("/storage/emulated/0", androidModelsFolder);
    #else
        string fullPath = Application.dataPath;
    #endif

        Debug.Log($"🔍 Looking for models at: {fullPath}, Exists? {Directory.Exists(fullPath)}");
        return fullPath;
    }
}
