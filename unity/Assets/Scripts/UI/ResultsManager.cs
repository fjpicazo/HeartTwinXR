using UnityEngine;
using TMPro;
using System;

/// <summary>
/// Displays the predicted classification result (Healthy / Sick / ASD / VSD)
/// based on whichever section exists in the classifier_results.json.
/// </summary>
public class ResultsManager : MonoBehaviour
{
    public static ResultsManager Instance { get; private set; }

    [Header("UI References")]
    public TextMeshProUGUI resultsTMP;

    [Header("Debug")]
    [TextArea(3, 10)]
    public string currentResultsRaw;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    public void DisplayResults(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            Debug.LogWarning("⚠️ Tried to display empty results text.");
            return;
        }

        currentResultsRaw = input;
        string displayText;

        try
        {
            UnifiedResults parsed = JsonUtility.FromJson<UnifiedResults>(input);
            displayText = FormatResults(parsed);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"⚠️ Failed to parse classifier results JSON: {e.Message}");
            displayText = input; // fallback to raw JSON
        }

        if (resultsTMP != null)
            resultsTMP.text = displayText;
        else
            Debug.LogWarning("⚠️ No UI text components assigned to ResultsManager.");
    }

    public void ClearResults()
    {
        currentResultsRaw = "";
        if (resultsTMP != null) resultsTMP.text = "";
    }

    // ------------------------------------------------------------
    // INTERNAL STRUCTS + HELPERS
    // ------------------------------------------------------------

    [Serializable]
    private class HealthyVsSick
    {
        public string label;
        public bool is_sick;
        public float confidence;
    }

    [Serializable]
    private class Confidences
    {
        public float ASD;
        public float VSD;
    }

    [Serializable]
    private class AsdVsdResult
    {
        public string predicted;
        public Confidences confidences;
    }

    [Serializable]
    private class UnifiedResults
    {
        public HealthyVsSick healthy_vs_sick;
        public AsdVsdResult asd_vsd_result;
    }

    private string FormatResults(UnifiedResults data)
    {
        if (data == null || data.healthy_vs_sick == null)
            return "⚠️ Invalid results format.";

        string label;
        float confidence = 0f;

        // 🧠 If ASD/VSD results exist → use that
        if (data.asd_vsd_result != null && !string.IsNullOrEmpty(data.asd_vsd_result.predicted))
        {
            label = data.asd_vsd_result.predicted;
            confidence = GetHighestConfidence(data.asd_vsd_result.confidences);
        }
        else
        {
            // 💚 Otherwise just Healthy/Sick
            label = data.healthy_vs_sick.label;
            confidence = data.healthy_vs_sick.confidence;
        }

        // 🤍 Always use white text
        const string color = "#FFFFFF";

        // 🧾 Display with two decimal places
        return $"<b>Predicted:</b> <color={color}>{label}</color> ({confidence * 100f:F2}%)";
    }

    private float GetHighestConfidence(Confidences conf)
    {
        if (conf == null) return 0f;
        return Mathf.Max(conf.ASD, conf.VSD);
    }
}
