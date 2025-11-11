// ======================= AssetPathUtils.cs =======================
using UnityEngine;
using System.IO;

/// <summary>
/// Utility methods for converting between Unity asset paths and filesystem paths.
/// </summary>
public static class AssetPathUtils
{
    /// <summary>
    /// Converts a Unity asset path to a full filesystem path.
    /// Example: "Assets/Resources/Prefabs/Part.prefab" -> "C:/Project/Assets/Resources/Prefabs/Part.prefab"
    /// </summary>
    /// <param name="assetPath">Unity asset path starting with "Assets/"</param>
    /// <returns>Full filesystem path, or null if assetPath is invalid</returns>
    public static string ConvertAssetPathToFilesystemPath(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath))
            return null;

        // Normalize separators for prefix checks
        string normalizedAssetPath = assetPath.Replace('\\', '/');

        // Check if this is an asset path (starts with "Assets/")
        if (!normalizedAssetPath.StartsWith("Assets/"))
            return assetPath; // Already a filesystem path or invalid

        const string streamingPrefix = "Assets/StreamingAssets/";
        if (normalizedAssetPath.StartsWith(streamingPrefix))
        {
            string relative = normalizedAssetPath.Substring(streamingPrefix.Length);
            string streamingBase = Application.streamingAssetsPath;

            if (string.IsNullOrEmpty(relative))
                return streamingBase.Replace('\\', '/');

            if (string.IsNullOrEmpty(streamingBase))
                return null;

            string combined = streamingBase.EndsWith("/")
                ? streamingBase + relative
                : streamingBase + "/" + relative;

            return combined.Replace('\\', '/');
        }

        // Convert asset path to full filesystem path
        // Application.dataPath is "path/to/project/Assets"
        // filePath is "Assets/Prefabs/Part.prefab"
        // Result should be "path/to/project/Assets/Prefabs/Part.prefab"
        string projectRoot = Path.GetDirectoryName(Application.dataPath);
        string filesystemPath = Path.Combine(projectRoot, normalizedAssetPath);

        // Normalize path separators
        filesystemPath = filesystemPath.Replace('\\', '/');

        return filesystemPath;
    }

    /// <summary>
    /// Converts a filesystem path to a Resources-relative path for Resources.Load().
    /// Returns null if the path is not in a Resources folder.
    /// Example: "C:/Project/Assets/Resources/Prefabs/Part.prefab" -> "Prefabs/Part"
    /// </summary>
    /// <param name="filesystemPath">Full filesystem path to a file in Resources folder</param>
    /// <returns>Resources-relative path without extension, or null if not in Resources folder</returns>
    public static string GetResourcesPathFromFilesystemPath(string filesystemPath)
    {
        if (string.IsNullOrEmpty(filesystemPath))
            return null;

        // Normalize path separators
        string normalizedPath = filesystemPath.Replace('\\', '/');

        // Check if path contains "/Resources/" folder
        int resourcesIndex = normalizedPath.IndexOf("/Resources/");
        if (resourcesIndex == -1)
        {
            // Not in a Resources folder
            return null;
        }

        // Extract path after "/Resources/"
        string pathAfterResources = normalizedPath.Substring(resourcesIndex + "/Resources/".Length);

        // Remove file extension for Resources.Load()
        string pathWithoutExtension = Path.ChangeExtension(pathAfterResources, null);

        return pathWithoutExtension;
    }

    /// <summary>
    /// Converts a Unity asset path directly to a Resources-relative path.
    /// Convenience method that combines asset path conversion and Resources path extraction.
    /// </summary>
    /// <param name="assetPath">Unity asset path starting with "Assets/"</param>
    /// <returns>Resources-relative path without extension, or null if not in Resources folder</returns>
    public static string GetResourcesPathFromAssetPath(string assetPath)
    {
        string filesystemPath = ConvertAssetPathToFilesystemPath(assetPath);
        if (filesystemPath == null)
            return null;

        return GetResourcesPathFromFilesystemPath(filesystemPath);
    }
}

