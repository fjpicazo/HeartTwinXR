using UnityEngine;

public class HeartBeatController : MonoBehaviour
{
    [Header("Global Heart Rate")]
    public float bpm = 72f;

    [Header("Intensity per group")]
    public float atriaScale = 0.04f;
    public float ventricleScale = 0.08f;
    public float arteryScale = 0.03f;

    [Header("Animation Controls")]
    public bool animationsEnabled = true; // ✅ Toggle for all animations
    public KeyCode toggleKey = KeyCode.H; // Optional hotkey to toggle (H = Heartbeat)

    public static HeartBeatController Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this.gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(this.gameObject);
    }


    void Update()
    {
        // Optional keyboard toggle (press H)
        if (Input.GetKeyDown(toggleKey))
        {
            ToggleAnimations();
        }
    }

    // ✅ Public API — can be linked to a UI Button (OnClick)
    public void ToggleAnimations()
    {
        animationsEnabled = !animationsEnabled;

        // Update all HeartBeatParts in the scene
        var parts = FindObjectsOfType<HeartBeatPart>();
        foreach (var part in parts)
        {
            part.enabled = animationsEnabled;
        }

        Debug.Log($"💓 Heartbeat animations {(animationsEnabled ? "ENABLED" : "DISABLED")}");
    }

    // ✅ Public API — called from CTObjectManager for any new/loaded object
    public void AttachOrConfigure(GameObject obj)
    {
        if (obj == null) return;

        var (type, intensity, offset) = GuessAnimForName(obj.name);

        if (type == HeartBeatPart.AnimType.None)
            return; // not a heart piece; ignore cleanly

        var part = obj.GetComponent<HeartBeatPart>();
        if (part == null) part = obj.AddComponent<HeartBeatPart>();

        part.Initialize(type, bpm, intensity, offset, recacheCenter: true);
        part.enabled = animationsEnabled; // respect toggle
    }

    // ✅ Called when a child is spawned from an animated parent
    public void AttachChildWithInheritance(GameObject child, GameObject parent)
    {
        if (child == null) return;

        var childPart = child.GetComponent<HeartBeatPart>();
        if (childPart == null) childPart = child.AddComponent<HeartBeatPart>();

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

        childPart.enabled = animationsEnabled; // respect toggle
    }

    // 🔍 Helper: decide animation parameters based on name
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
