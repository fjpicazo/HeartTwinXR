using System;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Helper methods for copying files out of StreamingAssets into a writable location.
/// </summary>
public static class StreamingAssetExtractor
{
    private const string StreamingAssetsMarker = "/StreamingAssets/";

    /// <summary>
    /// Ensures that a file located under StreamingAssets exists on disk inside persistentDataPath.
    /// Accepts absolute filesystem paths, Unity asset paths (starting with Assets/StreamingAssets),
    /// or relative paths that already start from the root of StreamingAssets.
    /// </summary>
    /// <param name="inputPath">Absolute, asset, or relative path pointing to a StreamingAssets file.</param>
    /// <param name="persistentPath">Resolved path within persistentDataPath once the file exists.</param>
    /// <param name="overwrite">Whether to overwrite an existing persistent file.</param>
    /// <returns>True if the file resides in StreamingAssets and now exists in persistentDataPath.</returns>
    public static bool TryEnsureStreamingFile(string inputPath, out string persistentPath, bool overwrite = false)
    {
        persistentPath = inputPath;

        if (string.IsNullOrEmpty(inputPath))
            return false;

        string relativePath = ExtractStreamingRelativePath(inputPath);
        if (string.IsNullOrEmpty(relativePath))
        {
            relativePath = ExtractPersistentRelativePath(inputPath);
            if (string.IsNullOrEmpty(relativePath))
                return false; // Not a StreamingAssets path.
        }

        return TryEnsureRelativeStreamingFile(relativePath, out persistentPath, overwrite);
    }

    /// <summary>
    /// Copies a file from StreamingAssets (relative path) to persistentDataPath if needed.
    /// Automatically updates the persistent copy if the source file is newer.
    /// </summary>
    public static bool TryEnsureRelativeStreamingFile(string relativePath, out string persistentPath, bool overwrite = false)
    {
        persistentPath = GetPersistentPath(relativePath);

        // Check if persistent file exists and compare timestamps if overwrite is not forced
        // Note: Timestamp comparison only works on non-Android platforms where we can access files directly
        bool needsUpdate = false;
#if !(UNITY_ANDROID && !UNITY_EDITOR)
        if (!overwrite && File.Exists(persistentPath))
        {
            // Compare timestamps - only skip if persistent is newer or same age as source
            string sourcePathForCheck = CombineStreamingPath(relativePath);
            
            if (File.Exists(sourcePathForCheck))
            {
                try
                {
                    DateTime sourceTime = File.GetLastWriteTime(sourcePathForCheck);
                    DateTime persistentTime = File.GetLastWriteTime(persistentPath);
                    
                    if (persistentTime >= sourceTime)
                    {
                        // Persistent is up-to-date, skip copy
                        return true;
                    }
                    // Source is newer, mark for update
                    needsUpdate = true;
                    Debug.Log($"StreamingAssetExtractor: Source file is newer, updating {relativePath}");
                }
                catch (Exception ex)
                {
                    // If timestamp comparison fails, log warning but proceed with copy
                    Debug.LogWarning($"StreamingAssetExtractor: Failed to compare timestamps for {relativePath}: {ex.Message}. Proceeding with copy.");
                    needsUpdate = true;
                }
            }
            else
            {
                // Source doesn't exist, keep existing persistent file
                return true;
            }
        }
#endif
        
        // If source is newer, force overwrite
        if (needsUpdate)
        {
            overwrite = true;
        }

        try
        {
            string directory = Path.GetDirectoryName(persistentPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }
        catch (IOException ioEx)
        {
            Debug.LogError($"StreamingAssetExtractor: Failed to prepare directory for {persistentPath}: {ioEx}");
            return false;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        string sourceUri = CombineStreamingPath(relativePath);
        using (UnityWebRequest request = UnityWebRequest.Get(sourceUri))
        {
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                Thread.Sleep(1);
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"StreamingAssetExtractor: Failed to fetch {sourceUri}: {request.error}");
                return false;
            }

            try
            {
                File.WriteAllBytes(persistentPath, request.downloadHandler.data);
                return true;
            }
            catch (IOException ioEx)
            {
                Debug.LogError($"StreamingAssetExtractor: Failed to write {persistentPath}: {ioEx}");
                return false;
            }
        }
#else
        string sourcePath = CombineStreamingPath(relativePath);
        if (!File.Exists(sourcePath))
        {
            Debug.LogWarning($"StreamingAssetExtractor: Source file not found at {sourcePath}");
            return false;
        }

        try
        {
            File.Copy(sourcePath, persistentPath, overwrite);
            return true;
        }
        catch (IOException ioEx)
        {
            Debug.LogError($"StreamingAssetExtractor: Failed to copy {sourcePath} -> {persistentPath}: {ioEx}");
            return false;
        }
#endif
    }

    private static string ExtractStreamingRelativePath(string path)
    {
        string normalized = path.Replace('\\', '/');

        string streamingBase = Application.streamingAssetsPath;
        if (!string.IsNullOrEmpty(streamingBase))
        {
            string normalizedBase = streamingBase.Replace('\\', '/');
            if (normalized.StartsWith(normalizedBase))
            {
                return normalized.Substring(normalizedBase.Length).TrimStart('/');
            }
        }

        int markerIndex = normalized.IndexOf(StreamingAssetsMarker);
        if (markerIndex >= 0)
        {
            return normalized.Substring(markerIndex + StreamingAssetsMarker.Length);
        }

        const string assetsPrefix = "Assets/StreamingAssets/";
        if (normalized.StartsWith(assetsPrefix))
            return normalized.Substring(assetsPrefix.Length);

        const string streamingPrefix = "StreamingAssets/";
        if (normalized.StartsWith(streamingPrefix))
            return normalized.Substring(streamingPrefix.Length);

        return null;
    }

    private static string ExtractPersistentRelativePath(string path)
    {
        string normalized = path.Replace('\\', '/');
        string persistentBase = Application.persistentDataPath;

        if (string.IsNullOrEmpty(persistentBase))
            return null;

        string normalizedPersistent = persistentBase.Replace('\\', '/');
        if (normalized.StartsWith(normalizedPersistent))
        {
            return normalized.Substring(normalizedPersistent.Length).TrimStart('/');
        }

        return null;
    }

    private static string GetPersistentPath(string relativePath)
    {
        string combined = Path.Combine(Application.persistentDataPath, relativePath);
        return combined.Replace('\\', '/');
    }

    private static string CombineStreamingPath(string relativePath)
    {
        string basePath = Application.streamingAssetsPath;
        if (string.IsNullOrEmpty(relativePath))
            return basePath;

        string sanitized = relativePath.Replace('\\', '/');

        if (string.IsNullOrEmpty(basePath))
            return sanitized;

        if (basePath.EndsWith("/"))
            return basePath + sanitized;

        return basePath + "/" + sanitized;
    }
}

