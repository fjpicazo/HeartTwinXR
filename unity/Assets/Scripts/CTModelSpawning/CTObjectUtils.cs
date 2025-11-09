// ======================= CTObjectUtils.cs =======================
using UnityEngine;

// Shared utility methods for CT object management
public static class CTObjectUtils
{
    // Get an immediate child by name, or create it if it doesn't exist.
    public static Transform GetOrCreateImmediateChild(Transform parent, string childName)
    {
        // Search for existing child
        for (int i = 0; i < parent.childCount; i++)
        {
            var c = parent.GetChild(i);
            if (c.name == childName) return c;
        }

        // Create new child if not found
        var go = new GameObject(childName);
        go.transform.SetParent(parent, false);
        return go.transform;
    }
}

