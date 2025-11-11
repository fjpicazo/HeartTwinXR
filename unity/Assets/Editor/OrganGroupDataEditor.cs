// ======================= OrganGroupDataEditor.cs =======================
using System;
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

        string normalizedFolderPath = SanitizeUserEnteredPath(groupData.folderPath);
        if (groupData.folderPath != normalizedFolderPath)
        {
            Undo.RecordObject(groupData, "Normalize Folder Path");
            groupData.folderPath = normalizedFolderPath;
            EditorUtility.SetDirty(groupData);
        }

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
        string refreshLabel = groupData.usesObjFiles
            ? "Refresh Parts from StreamingAssets Folder"
            : "Refresh Parts from Resources Folder";
        if (GUILayout.Button(refreshLabel, GUILayout.Height(30)))
        {
            AutoPopulatePartsFromFolder(groupData);
        }
        EditorGUI.EndDisabledGroup();

        EditorGUILayout.Space(5);
        string sanitizedFolderPath = SanitizeUserEnteredPath(groupData.folderPath);

        if (groupData.usesObjFiles)
        {
            EditorGUILayout.HelpBox(
                "OBJ workflow: Place OBJ/MTL and supporting files under Assets/StreamingAssets. " +
                "Example: 'Assets/StreamingAssets/OrganLibrary/MyGroup/Parts'. " +
                "Enter that asset-relative path in Folder Path. The button above pulls in every .obj, " +
                "and the runtime copies them to persistentDataPath for Quest/Android.",
                MessageType.Info);

            string folderPathPreview = string.IsNullOrEmpty(sanitizedFolderPath)
                ? "Assets/StreamingAssets/OrganLibrary/<Folder>"
                : sanitizedFolderPath;

            EditorGUILayout.HelpBox($"Current folder: {folderPathPreview}", MessageType.None);

            if (!string.IsNullOrEmpty(sanitizedFolderPath))
            {
                if (!sanitizedFolderPath.StartsWith("Assets/StreamingAssets"))
                {
                    EditorGUILayout.HelpBox(
                        "⚠️ OBJ folders should live under Assets/StreamingAssets so they ship with the build.",
                        MessageType.Warning);
                }
            }
        }
        else
        {
            EditorGUILayout.HelpBox(
                "Prefab workflow: Store prefabs under Assets/Resources so they can be loaded at runtime. " +
                "Example: 'Assets/Resources/Prefab/OrganLibrary/MyGroup'. " +
                "Enter that asset-relative path in Folder Path, then click the button above to add every prefab as a part.",
                MessageType.Info);

            string folderPathPreview = string.IsNullOrEmpty(sanitizedFolderPath)
                ? "Assets/Resources/<Folder>"
                : sanitizedFolderPath;

            EditorGUILayout.HelpBox($"Current folder: {folderPathPreview}", MessageType.None);

            if (!string.IsNullOrEmpty(sanitizedFolderPath) && !sanitizedFolderPath.StartsWith("Assets/Resources"))
            {
                EditorGUILayout.HelpBox(
                    "⚠️ Prefabs must live inside Assets/Resources to be loaded with Resources.Load at runtime.",
                    MessageType.Warning);
            }
        }
    }

    private static string SanitizeUserEnteredPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return string.Empty;

        string normalized = rawPath.Trim().Trim('"').Replace('\\', '/');

        if (normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, "Assets", StringComparison.OrdinalIgnoreCase))
        {
            return EnsureAssetsPrefixCasing(normalized);
        }

        int assetsIndex = normalized.IndexOf("/Assets/", StringComparison.OrdinalIgnoreCase);
        if (assetsIndex >= 0 && assetsIndex + 1 < normalized.Length)
        {
            string relative = normalized.Substring(assetsIndex + 1);
            return EnsureAssetsPrefixCasing(relative);
        }

        if (normalized.EndsWith("/Assets", StringComparison.OrdinalIgnoreCase))
        {
            return "Assets";
        }

        return normalized;
    }

    private static string EnsureAssetsPrefixCasing(string path)
    {
        if (string.IsNullOrEmpty(path))
            return path;

        if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
        {
            return "Assets" + path.Substring(6);
        }

        if (string.Equals(path, "Assets", StringComparison.OrdinalIgnoreCase))
        {
            return "Assets";
        }

        return path;
    }

    private void AutoPopulatePartsFromFolder(OrganGroupData groupData)
    {
        if (string.IsNullOrEmpty(groupData.folderPath))
        {
            Debug.LogWarning("⚠️ Folder path is empty. Please enter a folder path.");
            return;
        }

        // Normalize path and strip any absolute computer-specific prefixes
        string folderPath = SanitizeUserEnteredPath(groupData.folderPath);

        if (folderPath != groupData.folderPath)
        {
            groupData.folderPath = folderPath;
            EditorUtility.SetDirty(groupData);
        }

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
        
        string streamingAssetsRoot = Application.dataPath.Replace('\\', '/') + "/StreamingAssets";

        foreach (string objFile in objFiles)
        {
            string normalizedObjPath = objFile.Replace('\\', '/');
            if (normalizedObjPath.StartsWith(streamingAssetsRoot))
            {
                normalizedObjPath = "Assets/StreamingAssets" + normalizedObjPath.Substring(streamingAssetsRoot.Length);
            }
            normalizedObjPath = SanitizeUserEnteredPath(normalizedObjPath);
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

