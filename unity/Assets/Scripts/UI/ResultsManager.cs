using UnityEngine;
using TMPro;
using System;
using System.Collections.Generic;

public class ResultsManager : MonoBehaviour
{
    public static ResultsManager Instance { get; private set; }

    [Header("Classifier Board")]
    [Tooltip("Parent content transform of your scroll view (e.g., ScrollView/Viewport/Content).")]
    [SerializeField] private Transform boardContent;

    [Tooltip("Prefab that contains two TMP text fields: Folder Name + Result Text.")]
    [SerializeField] private GameObject resultPanelPrefab;

    // Track per-folder panels + raw json
    private readonly Dictionary<string, ResultPanelUI> _panelsByFolder = new();
    private readonly Dictionary<string, string> _rawByFolder = new();

    [Header("Debug")]
    [TextArea(3, 10)] public string currentResultsRaw;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    // ----------------------------------------------------------------
    // PUBLIC API
    // ----------------------------------------------------------------

    /// <summary>
    /// Create/Update the classifier panel for a specific folder.
    /// </summary>
    /// <param name="folderName">Folder id/display name (e.g., case folder)</param>
    /// <param name="inputJson">classifier_results.json contents</param>
    public void DisplayResults(string folderName, string inputJson)
    {
        if (string.IsNullOrEmpty(folderName))
        {
            Debug.LogWarning("⚠️ DisplayResults: folderName is null/empty.");
            return;
        }

        if (string.IsNullOrEmpty(inputJson))
        {
            Debug.LogWarning($"⚠️ DisplayResults: empty JSON for folder '{folderName}'.");
            return;
        }

        currentResultsRaw = inputJson;        // legacy
        _rawByFolder[folderName] = inputJson; // per-folder

        string displayText;
        try
        {
            UnifiedResults parsed = JsonUtility.FromJson<UnifiedResults>(inputJson);
            displayText = FormatResults(parsed);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"⚠️ Failed to parse classifier results JSON for '{folderName}': {e.Message}");
            displayText = inputJson; // fallback to raw JSON
        }

        // Create / update the folder panel
        UpsertPanel(folderName, displayText);
    }

    /// <summary>
    /// Remove a single folder's classifier panel (e.g., when its objects are unloaded).
    /// </summary>
    public void RemoveFolderPanel(string folderName)
    {
        if (string.IsNullOrEmpty(folderName)) return;

        if (_panelsByFolder.TryGetValue(folderName, out var panel) && panel != null)
        {
            Destroy(panel.gameObject);
        }
        _panelsByFolder.Remove(folderName);
        _rawByFolder.Remove(folderName);

    }

    /// <summary>
    /// Helper you can call from your OrganLibraryManager on unload.
    /// </summary>
    public void NotifyFolderUnloaded(string folderName)
    {
        RemoveFolderPanel(folderName);
    }

    /// <summary>
    /// Remove all panels + legacy text.
    /// </summary>
    public void ClearResults()
    {
        currentResultsRaw = "";

        foreach (var kvp in _panelsByFolder)
        {
            if (kvp.Value) Destroy(kvp.Value.gameObject);
        }
        _panelsByFolder.Clear();
        _rawByFolder.Clear();
    }

    // ----------------------------------------------------------------
    // INTERNALS
    // ----------------------------------------------------------------

    private void UpsertPanel(string folderName, string displayText)
    {
        if (boardContent == null || resultPanelPrefab == null)
        {
            Debug.LogWarning("⚠️ ResultsManager: boardContent or resultPanelPrefab not assigned.");
            return;
        }

        // Update if exists
        if (_panelsByFolder.TryGetValue(folderName, out var existing) && existing != null)
        {
            existing.Set(folderName, displayText);
            return;
        }

        // Create new
        GameObject go = Instantiate(resultPanelPrefab, boardContent);
        var ui = go.GetComponent<ResultPanelUI>();
        if (ui == null)
        {
            Debug.LogWarning("⚠️ ResultPanelPrefab missing ResultPanelUI component.");
            return;
        }

        ui.Set(folderName, displayText);
        _panelsByFolder[folderName] = ui;
    }

    // ------------------------------------------------------------
    // JSON STRUCTS + FORMATTER (same logic you had)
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

        // If ASD/VSD exists, prefer that
        if (data.asd_vsd_result != null && !string.IsNullOrEmpty(data.asd_vsd_result.predicted))
        {
            label = data.asd_vsd_result.predicted;
            confidence = GetHighestConfidence(data.asd_vsd_result.confidences);
        }
        else
        {
            label = data.healthy_vs_sick.label;
            confidence = data.healthy_vs_sick.confidence;
        }

        const string color = "#FFFFFF";
        return $"<b>Predicted:</b> <color={color}>{label}</color> ({confidence * 100f:F2}%)";
    }

    private float GetHighestConfidence(Confidences conf)
    {
        if (conf == null) return 0f;
        return Mathf.Max(conf.ASD, conf.VSD);
    }
}
