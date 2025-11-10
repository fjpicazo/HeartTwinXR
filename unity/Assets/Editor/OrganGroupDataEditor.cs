// ======================= OrganGroupDataEditor.cs =======================
using UnityEngine;
using UnityEditor;
using System.IO;
using System.Collections.Generic;

[CustomEditor(typeof(OrganGroupData))]
public class OrganGroupDataEditor : Editor
{
    private string lastFolderPath = "";
    private bool lastUsesObjFiles = false;

    public override void OnInspectorGUI()
    {
        OrganGroupData groupData = (OrganGroupData)target;

        // Skip auto-population for runtime groups
        if (groupData.isCreatedAtRuntime)
        {
            DrawDefaultInspector();
            return;
        }

        EditorGUI.BeginChangeCheck();
        
        // Draw default inspector
        DrawDefaultInspector();

        // Check if folderPath or usesObjFiles has changed
        bool valuesChanged = EditorGUI.EndChangeCheck();
        bool folderPathChanged = valuesChanged && groupData.folderPath != lastFolderPath && !string.IsNullOrEmpty(groupData.folderPath);
        bool usesObjFilesChanged = valuesChanged && groupData.usesObjFiles != lastUsesObjFiles;
        
        if (folderPathChanged)
        {
            lastFolderPath = groupData.folderPath;
            lastUsesObjFiles = groupData.usesObjFiles;
            // Use delayCall to avoid modifying assets during OnInspectorGUI
            EditorApplication.delayCall += () => {
                if (groupData != null)
                    AutoPopulatePartsFromFolder(groupData);
            };
        }
        else if (usesObjFilesChanged && !string.IsNullOrEmpty(groupData.folderPath))
        {
            lastUsesObjFiles = groupData.usesObjFiles;
            // If usesObjFiles changed, re-populate with the appropriate file type
            EditorApplication.delayCall += () => {
                if (groupData != null)
                    AutoPopulatePartsFromFolder(groupData);
            };
        }
        else if (valuesChanged)
        {
            // Update tracked values even if we don't auto-populate
            lastFolderPath = groupData.folderPath;
            lastUsesObjFiles = groupData.usesObjFiles;
        }

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("Auto-Populate Parts", EditorStyles.boldLabel);

        // Manual refresh button
        EditorGUI.BeginDisabledGroup(string.IsNullOrEmpty(groupData.folderPath));
        if (GUILayout.Button("Refresh Parts from Folder", GUILayout.Height(30)))
        {
            AutoPopulatePartsFromFolder(groupData);
        }
        EditorGUI.EndDisabledGroup();

        EditorGUILayout.Space(5);
        string helpText = groupData.usesObjFiles
            ? "Enter a folder path in the Folder Path field above. " +
              "All .obj files in that folder will be automatically added as organ parts when you change the folder path. " +
              "This can be an asset path (e.g., 'Assets/Resources/Models/OrganGroup') or a filesystem path."
            : "Enter an asset folder path (e.g., 'Assets/Resources/Prefabs/OrganGroup') in the Folder Path field above. " +
              "All .prefab files in that folder will be automatically added as organ parts when you change the folder path.";
        EditorGUILayout.HelpBox(helpText, MessageType.Info);
    }

    private void AutoPopulatePartsFromFolder(OrganGroupData groupData)
    {
        if (string.IsNullOrEmpty(groupData.folderPath))
        {
            Debug.LogWarning("⚠️ Folder path is empty. Please enter a folder path.");
            return;
        }

        // Normalize path
        string folderPath = groupData.folderPath.Replace('\\', '/');

        // Check if this group uses .obj files or prefabs
        if (groupData.usesObjFiles)
        {
            AutoPopulateFromObjFiles(groupData, folderPath);
        }
        else
        {
            AutoPopulateFromPrefabs(groupData, folderPath);
        }
    }

    private void AutoPopulateFromObjFiles(OrganGroupData groupData, string folderPath)
    {
        // Convert asset path to filesystem path if needed
        string filesystemPath = folderPath;
        if (folderPath.StartsWith("Assets/"))
        {
            // Convert asset path to filesystem path
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            filesystemPath = Path.Combine(projectRoot, folderPath).Replace('\\', '/');
        }

        // Check if folder exists
        if (!Directory.Exists(filesystemPath))
        {
            Debug.LogWarning($"⚠️ Folder does not exist: {filesystemPath}");
            return;
        }

        // Find all .obj files in the folder
        string[] objFiles = Directory.GetFiles(filesystemPath, "*.obj");
        if (objFiles.Length == 0)
        {
            Debug.LogWarning($"⚠️ No .obj files found in folder: {filesystemPath}");
            // Clear existing parts if no .obj files found
            if (groupData.parts != null)
            {
                groupData.parts.Clear();
                EditorUtility.SetDirty(groupData);
            }
            return;
        }

        // Initialize parts list if null
        if (groupData.parts == null)
        {
            groupData.parts = new List<OrganPartData>();
        }

        // Create dictionaries for existing parts (by name and filePath)
        Dictionary<string, OrganPartData> existingPartsByName = new Dictionary<string, OrganPartData>();
        Dictionary<string, OrganPartData> existingPartsByPath = new Dictionary<string, OrganPartData>();
        foreach (var part in groupData.parts)
        {
            if (part != null)
            {
                // Match by name (for when folder changes but file name stays same)
                if (!string.IsNullOrEmpty(part.organPartName))
                {
                    existingPartsByName[part.organPartName] = part;
                }
                // Match by filePath (for exact matches)
                if (!string.IsNullOrEmpty(part.filePath))
                {
                    string normalizedPath = part.filePath.Replace('\\', '/');
                    existingPartsByPath[normalizedPath] = part;
                }
            }
        }

        // Create or update parts for each .obj file
        List<OrganPartData> newParts = new List<OrganPartData>();
        HashSet<string> usedParts = new HashSet<string>();
        
        foreach (string objFile in objFiles)
        {
            string normalizedObjPath = objFile.Replace('\\', '/');
            string partName = Path.GetFileNameWithoutExtension(objFile);
            OrganPartData existingPart = null;

            // First try to match by exact filePath
            if (existingPartsByPath.TryGetValue(normalizedObjPath, out existingPart))
            {
                // Exact match - keep as is
                newParts.Add(existingPart);
                usedParts.Add(normalizedObjPath);
                usedParts.Add(partName);
            }
            // Then try to match by name (folder changed but file name same)
            else if (existingPartsByName.TryGetValue(partName, out existingPart) && !usedParts.Contains(partName))
            {
                // Same file name, different folder - update filePath
                existingPart.filePath = normalizedObjPath;
                EditorUtility.SetDirty(existingPart);
                newParts.Add(existingPart);
                usedParts.Add(normalizedObjPath);
                usedParts.Add(partName);
                Debug.Log($"🔄 Updated part '{partName}' filePath to: {normalizedObjPath}");
            }
            else
            {
                // New .obj file - create new part
                OrganPartData newPart = CreateInstance<OrganPartData>();
                newPart.organPartName = partName;
                newPart.filePath = normalizedObjPath;

                // Save the part as an asset in the same folder as the OrganGroupData
                string groupAssetPath = AssetDatabase.GetAssetPath(groupData);
                string groupFolder = Path.GetDirectoryName(groupAssetPath).Replace('\\', '/');
                
                // Create a subfolder for parts if it doesn't exist
                string partsFolder = groupFolder + "/OrganParts";
                if (!AssetDatabase.IsValidFolder(partsFolder))
                {
                    // Create the OrganParts subfolder inside the group folder
                    string result = AssetDatabase.CreateFolder(groupFolder, "OrganParts");
                    if (!string.IsNullOrEmpty(result))
                    {
                        partsFolder = result;
                    }
                }

                // Save the part asset
                string partAssetPath = $"{partsFolder}/{partName}.asset";
                // Ensure the asset path is unique (in case part already exists from different folder)
                partAssetPath = AssetDatabase.GenerateUniqueAssetPath(partAssetPath);
                AssetDatabase.CreateAsset(newPart, partAssetPath);
                AssetDatabase.SaveAssets();

                newParts.Add(newPart);
                usedParts.Add(normalizedObjPath);
                usedParts.Add(partName);
                Debug.Log($"✅ Created part: {partName} from {normalizedObjPath}");
            }
        }

        // Remove parts that are no longer in the folder
        foreach (var part in groupData.parts)
        {
            if (part != null && !newParts.Contains(part))
            {
                Debug.Log($"🗑️ Removing part no longer in folder: {part.organPartName}");
                // Delete the asset file
                string partAssetPath = AssetDatabase.GetAssetPath(part);
                if (!string.IsNullOrEmpty(partAssetPath) && AssetDatabase.LoadAssetAtPath<OrganPartData>(partAssetPath) != null)
                {
                    AssetDatabase.DeleteAsset(partAssetPath);
                }
            }
        }

        // Update the parts list
        groupData.parts = newParts;
        EditorUtility.SetDirty(groupData);
        AssetDatabase.SaveAssets();

        Debug.Log($"✅ Auto-populated {newParts.Count} parts from .obj files in folder: {filesystemPath}");
    }

    private void AutoPopulateFromPrefabs(OrganGroupData groupData, string folderPath)
    {
        // For prefabs, folderPath must be an asset path
        if (!folderPath.StartsWith("Assets/"))
        {
            Debug.LogWarning($"⚠️ Folder path must start with 'Assets/' for prefabs. Got: {folderPath}");
            return;
        }

        // Check if folder exists
        if (!AssetDatabase.IsValidFolder(folderPath))
        {
            Debug.LogWarning($"⚠️ Folder does not exist: {folderPath}");
            return;
        }

        // Find all prefabs in the folder
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { folderPath });
        if (guids.Length == 0)
        {
            Debug.LogWarning($"⚠️ No prefabs found in folder: {folderPath}");
            // Clear existing parts if no prefabs found
            if (groupData.parts != null)
            {
                groupData.parts.Clear();
                EditorUtility.SetDirty(groupData);
            }
            return;
        }

        // Initialize parts list if null
        if (groupData.parts == null)
        {
            groupData.parts = new List<OrganPartData>();
        }

        // Create dictionaries for existing parts (by name and filePath)
        Dictionary<string, OrganPartData> existingPartsByName = new Dictionary<string, OrganPartData>();
        Dictionary<string, OrganPartData> existingPartsByPath = new Dictionary<string, OrganPartData>();
        foreach (var part in groupData.parts)
        {
            if (part != null)
            {
                // Match by name (for when folder changes but prefab name stays same)
                if (!string.IsNullOrEmpty(part.organPartName))
                {
                    existingPartsByName[part.organPartName] = part;
                }
                // Match by filePath (for exact matches)
                if (!string.IsNullOrEmpty(part.filePath))
                {
                    existingPartsByPath[part.filePath] = part;
                }
            }
        }

        // Create or update parts for each prefab
        List<OrganPartData> newParts = new List<OrganPartData>();
        HashSet<string> usedParts = new HashSet<string>();
        
        foreach (string guid in guids)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            
            // Skip if not a prefab file
            if (!assetPath.EndsWith(".prefab"))
                continue;

            string partName = Path.GetFileNameWithoutExtension(assetPath);
            OrganPartData existingPart = null;

            // First try to match by exact filePath (same folder, same prefab)
            if (existingPartsByPath.TryGetValue(assetPath, out existingPart))
            {
                // Exact match - keep as is, just update filePath in case it changed
                if (existingPart.filePath != assetPath)
                {
                    existingPart.filePath = assetPath;
                    EditorUtility.SetDirty(existingPart);
                }
                newParts.Add(existingPart);
                usedParts.Add(assetPath);
                usedParts.Add(partName);
            }
            // Then try to match by name (folder changed but prefab name same)
            else if (existingPartsByName.TryGetValue(partName, out existingPart) && !usedParts.Contains(partName))
            {
                // Same prefab name, different folder - update filePath
                existingPart.filePath = assetPath;
                EditorUtility.SetDirty(existingPart);
                newParts.Add(existingPart);
                usedParts.Add(assetPath);
                usedParts.Add(partName);
                Debug.Log($"🔄 Updated part '{partName}' filePath to: {assetPath}");
            }
            else
            {
                // New prefab - create new part
                OrganPartData newPart = CreateInstance<OrganPartData>();
                newPart.organPartName = partName;
                newPart.filePath = assetPath;

                // Save the part as an asset in the same folder as the OrganGroupData
                string groupAssetPath = AssetDatabase.GetAssetPath(groupData);
                string groupFolder = Path.GetDirectoryName(groupAssetPath).Replace('\\', '/');
                
                // Create a subfolder for parts if it doesn't exist
                string partsFolder = groupFolder + "/OrganParts";
                if (!AssetDatabase.IsValidFolder(partsFolder))
                {
                    // Create the OrganParts subfolder inside the group folder
                    string result = AssetDatabase.CreateFolder(groupFolder, "OrganParts");
                    if (!string.IsNullOrEmpty(result))
                    {
                        partsFolder = result;
                    }
                }

                // Save the part asset
                string partAssetPath = $"{partsFolder}/{partName}.asset";
                // Ensure the asset path is unique (in case part already exists from different folder)
                partAssetPath = AssetDatabase.GenerateUniqueAssetPath(partAssetPath);
                AssetDatabase.CreateAsset(newPart, partAssetPath);
                AssetDatabase.SaveAssets();

                newParts.Add(newPart);
                usedParts.Add(assetPath);
                usedParts.Add(partName);
                Debug.Log($"✅ Created part: {partName} from {assetPath}");
            }
        }

        // Remove parts that are no longer in the folder (not in usedParts)
        foreach (var part in groupData.parts)
        {
            if (part != null && !newParts.Contains(part))
            {
                Debug.Log($"🗑️ Removing part no longer in folder: {part.organPartName}");
                // Delete the asset file
                string partAssetPath = AssetDatabase.GetAssetPath(part);
                if (!string.IsNullOrEmpty(partAssetPath) && AssetDatabase.LoadAssetAtPath<OrganPartData>(partAssetPath) != null)
                {
                    AssetDatabase.DeleteAsset(partAssetPath);
                }
            }
        }

        // Update the parts list
        groupData.parts = newParts;
        EditorUtility.SetDirty(groupData);
        AssetDatabase.SaveAssets();

        Debug.Log($"✅ Auto-populated {newParts.Count} parts from prefabs in folder: {folderPath}");
    }

    private void OnEnable()
    {
        OrganGroupData groupData = (OrganGroupData)target;
        lastFolderPath = groupData.folderPath;
        lastUsesObjFiles = groupData.usesObjFiles;
    }
}

