using UnityEngine;
using TMPro;
using UnityEngine.UI;
using System;

/// <summary>
/// Displays only the predicted disease and its confidence on the results board.
/// </summary>
public class ResultsManager : MonoBehaviour
{
    public static ResultsManager Instance { get; private set; }

    [Header("UI References")]
    [Tooltip("Assign your TextMeshProUGUI or Text component that displays the results.")]
    public TextMeshProUGUI resultsTMP;

    [Header("Debug")]
    [TextArea(3, 10)]
    public string currentResultsRaw; // Stores last JSON text received

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    /// <summary>
    /// Displays the parsed classifier results on the results board.
    /// </summary>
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
            // Parse the JSON into the result structure
            ClassifierResults parsed = JsonUtility.FromJson<ClassifierResults>(input);
            displayText = FormatResults(parsed);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"⚠️ Failed to parse classifier results JSON: {e.Message}");
            displayText = input; // fallback
        }

        // Update UI
        if (resultsTMP != null)
            resultsTMP.text = displayText;
        else
            Debug.LogWarning("⚠️ No UI text components assigned to ResultsManager.");

        Debug.Log("✅ Displayed classifier results on board.");
    }

    /// <summary>
    /// Clears the results board.
    /// </summary>
    public void ClearResults()
    {
        currentResultsRaw = "";

        if (resultsTMP != null) resultsTMP.text = "";

        Debug.Log("🧹 Cleared results board.");
    }

    // ------------------------------------------------------------
    // INTERNAL STRUCTS + HELPERS
    // ------------------------------------------------------------
    [Serializable]
    private class Confidences
    {
        public float ASD;
        public float VSD;
    }

    [Serializable]
    private class ClassifierResults
    {
        public string predicted;
        public Confidences confidences;
        public string[] labels;
    }

    private string FormatResults(ClassifierResults data)
    {
        if (data == null)
            return "⚠️ Invalid classifier results format.";

        string predicted = data.predicted;
        float confidence = 0f;

        // Retrieve the correct confidence based on prediction
        if (data.confidences != null)
        {
            if (predicted == "ASD") confidence = data.confidences.ASD;
            else if (predicted == "VSD") confidence = data.confidences.VSD;
        }

        // Format display
        string formatted = $"<b> Predicted:</b> {predicted} ({confidence * 100f:F1}%)";
        return formatted;
    }
}
