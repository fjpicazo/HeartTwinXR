using UnityEngine;

[DisallowMultipleComponent]
public class HeartBeatPart : MonoBehaviour
{
    public enum AnimType { None, Atria, Ventricle, Artery }

    [Header("Assigned by Manager")]
    public AnimType animType = AnimType.None;
    public float bpm = 72f;
    public float intensity = 0.05f;      // amount of scale change (0–0.2 typical)
    public float phaseOffset = 0.0f;     // 0 atria, ~0.15 ventricle, ~0.18 artery

    [Header("Cached")]
    [SerializeField] private Vector3 baseScale = Vector3.zero;
    [SerializeField] private Vector3 localCenter = Vector3.zero;

    private float beatDuration;

    /// <summary>Initialize this part with parameters; call once when attaching/configuring.</summary>
    public void Initialize(AnimType type, float bpm, float intensity, float phaseOffset, bool recacheCenter = true)
    {
        this.animType = type;
        this.bpm = bpm;
        this.intensity = Mathf.Max(0f, intensity);
        this.phaseOffset = Mathf.Clamp01(phaseOffset);

        beatDuration = (bpm > 0f) ? 60f / bpm : 1f;

        if (baseScale == Vector3.zero)
            baseScale = transform.localScale;

        if (recacheCenter || localCenter == Vector3.zero)
            localCenter = ComputeLocalCenter();
    }

    /// <summary>Copy settings from another HeartBeatPart (used for children inheriting).</summary>
    public void InheritFrom(HeartBeatPart parent)
    {
        if (parent == null) return;

        // Keep *this* mesh’s own base scale/center, only copy the beat settings.
        Initialize(parent.animType, parent.bpm, parent.intensity, parent.phaseOffset, recacheCenter: true);
    }

    private void Awake()
    {
        if (beatDuration <= 0f)
            beatDuration = (bpm > 0f) ? 60f / bpm : 1f;

        if (baseScale == Vector3.zero)
            baseScale = transform.localScale;

        if (localCenter == Vector3.zero)
            localCenter = ComputeLocalCenter();
    }

    private void Update()
    {
        if (animType == AnimType.None || bpm <= 0f) return;

        float phase = (Time.time % beatDuration) / beatDuration;
        float beat = BeatWave(phase, phaseOffset);

        // Scale around mesh’s visual center
        float scaleFactor = 1f - beat * intensity;
        Vector3 worldCenterBefore = transform.TransformPoint(localCenter);
        transform.localScale = baseScale * scaleFactor;
        Vector3 worldCenterAfter = transform.TransformPoint(localCenter);
        transform.position += (worldCenterBefore - worldCenterAfter);
    }

    // Heartbeat shape: quick systole, slower diastole
    private float BeatWave(float phase, float offset)
    {
        phase = (phase - offset + 1f) % 1f;
        if (phase < 0.15f)       // quick upstroke (contraction)
            return 1f - Mathf.Cos(phase / 0.15f * Mathf.PI);
        if (phase < 0.5f)        // slower relaxation
            return Mathf.Cos((phase - 0.15f) / 0.35f * Mathf.PI) * 0.5f + 0.5f;
        return 0f;
    }

    private Vector3 ComputeLocalCenter()
    {
        var rend = GetComponentInChildren<Renderer>();
        if (rend == null) return Vector3.zero;
        return transform.InverseTransformPoint(rend.bounds.center);
    }
}
