using UnityEngine;

public class HeartBeatController : MonoBehaviour
{
    [Header("Heart Rate (Beats Per Minute)")]
    public float bpm = 72f;

    [Header("Intensity")]
    public float atriaScale = 0.04f;
    public float ventricleScale = 0.08f;
    public float arteryScale = 0.03f;

    [Header("References (assign directly)")]
    public Transform atriumLeft;
    public Transform atriumRight;
    public Transform ventricleLeft;
    public Transform ventricleRight;
    public Transform myocardium;
    public Transform aorta;
    public Transform pulmonaryArtery;

    private Vector3 atriumLBase, atriumRBase, ventLBase, ventRBase, myoBase, aortaBase, pulmBase;
    private float beatTimer = 0f;
    private float beatDuration;

    // We'll store local-space centers for stability
    private Vector3 atriumLCenter, atriumRCenter, ventLCenter, ventRCenter, myoCenter, aortaCenter, pulmCenter;

    void Start()
    {
        beatDuration = 60f / bpm;

        // Store base scales
        atriumLBase = atriumLeft ? atriumLeft.localScale : Vector3.one;
        atriumRBase = atriumRight ? atriumRight.localScale : Vector3.one;
        ventLBase = ventricleLeft ? ventricleLeft.localScale : Vector3.one;
        ventRBase = ventricleRight ? ventricleRight.localScale : Vector3.one;
        myoBase = myocardium ? myocardium.localScale : Vector3.one;
        aortaBase = aorta ? aorta.localScale : Vector3.one;
        pulmBase = pulmonaryArtery ? pulmonaryArtery.localScale : Vector3.one;

        // Precompute each object's local-space geometric center
        atriumLCenter = GetLocalCenter(atriumLeft);
        atriumRCenter = GetLocalCenter(atriumRight);
        ventLCenter = GetLocalCenter(ventricleLeft);
        ventRCenter = GetLocalCenter(ventricleRight);
        myoCenter = GetLocalCenter(myocardium);
        aortaCenter = GetLocalCenter(aorta);
        pulmCenter = GetLocalCenter(pulmonaryArtery);
    }

    void Update()
    {
        beatTimer += Time.deltaTime;
        float phase = (beatTimer % beatDuration) / beatDuration;

        float atriaBeat = BeatWave(phase, 0.0f);
        float ventricleBeat = BeatWave(phase, 0.15f);
        float arteryBeat = BeatWave(phase, 0.18f);

        ApplyScaleLocal(atriumLeft, atriumLBase, atriumLCenter, atriaBeat, atriaScale);
        ApplyScaleLocal(atriumRight, atriumRBase, atriumRCenter, atriaBeat, atriaScale);

        ApplyScaleLocal(ventricleLeft, ventLBase, ventLCenter, ventricleBeat, ventricleScale);
        ApplyScaleLocal(ventricleRight, ventRBase, ventRCenter, ventricleBeat, ventricleScale);

        ApplyScaleLocal(myocardium, myoBase, myoCenter, ventricleBeat, ventricleScale * 0.5f);

        ApplyScaleLocal(aorta, aortaBase, aortaCenter, arteryBeat, arteryScale);
        ApplyScaleLocal(pulmonaryArtery, pulmBase, pulmCenter, arteryBeat, arteryScale);
    }

    float BeatWave(float phase, float offset)
    {
        phase = (phase - offset + 1f) % 1f;
        float beat = 0f;
        if (phase < 0.15f)
            beat = 1f - Mathf.Cos(phase / 0.15f * Mathf.PI);
        else if (phase < 0.5f)
            beat = Mathf.Cos((phase - 0.15f) / 0.35f * Mathf.PI) * 0.5f + 0.5f;
        else
            beat = 0f;
        return beat;
    }

    // ✅ Stable local-space scaling
    void ApplyScaleLocal(Transform target, Vector3 baseScale, Vector3 localCenter, float beat, float intensity)
    {
        if (!target) return;

        float scaleFactor = 1f - beat * intensity;

        // Move the transform so that its local center remains visually fixed
        Vector3 worldCenterBefore = target.TransformPoint(localCenter);
        target.localScale = baseScale * scaleFactor;
        Vector3 worldCenterAfter = target.TransformPoint(localCenter);

        Vector3 correction = worldCenterBefore - worldCenterAfter;
        target.position += correction;
    }

    // Get mesh center in *local space* for stable offset math
    Vector3 GetLocalCenter(Transform t)
    {
        if (!t) return Vector3.zero;
        Renderer rend = t.GetComponentInChildren<Renderer>();
        if (!rend) return Vector3.zero;

        // Convert world-space bounds center into local-space coordinates
        return t.InverseTransformPoint(rend.bounds.center);
    }
}
