using UnityEngine;

public class HeartBeatController : MonoBehaviour
{
    [Header("Global Heart Rate")]
    public float bpm = 72f;

    [Header("Intensity per group")]
    public float atriaScale = 0.04f;
    public float ventricleScale = 0.08f;
    public float arteryScale = 0.03f;

    // Public API — call from CTObjectManager for any new/loaded object
    public void AttachOrConfigure(GameObject obj)
    {
        if (obj == null) return;

        // Decide animation type by name
        var (type, intensity, offset) = GuessAnimForName(obj.name);

        if (type == HeartBeatPart.AnimType.None)
            return; // not a heart piece; ignore cleanly

        var part = obj.GetComponent<HeartBeatPart>();
        if (part == null) part = obj.AddComponent<HeartBeatPart>();

        part.Initialize(type, bpm, intensity, offset, recacheCenter: true);
    }

    // Public API — call when a child is spawned from a parent that already animates
    public void AttachChildWithInheritance(GameObject child, GameObject parent)
    {
        if (child == null) return;

        var childPart = child.GetComponent<HeartBeatPart>();
        if (childPart == null) childPart = child.AddComponent<HeartBeatPart>();

        // If parent has a script, copy from it; else fall back to name-based guess for child
        var parentPart = parent != null ? parent.GetComponent<HeartBeatPart>() : null;
        if (parentPart != null)
        {
            childPart.InheritFrom(parentPart);
        }
        else
        {
            var (type, intensity, offset) = GuessAnimForName(child.name);
            if (type == HeartBeatPart.AnimType.None) return;
            childPart.Initialize(type, bpm, intensity, offset, recacheCenter: true);
        }
    }

    // Simple name → type/intensity/offset resolver
    private (HeartBeatPart.AnimType type, float intensity, float offset) GuessAnimForName(string objName)
    {
        string n = (objName ?? "").ToLower();

        if (n.Contains("atrium"))
            return (HeartBeatPart.AnimType.Atria, atriaScale, 0.00f);

        if (n.Contains("ventricle") || n.Contains("myocardium"))
            return (HeartBeatPart.AnimType.Ventricle, ventricleScale, 0.15f);

        if (n.Contains("aorta") || n.Contains("pulmonary"))
            return (HeartBeatPart.AnimType.Artery, arteryScale, 0.18f);

        return (HeartBeatPart.AnimType.None, 0f, 0f);
    }
}
