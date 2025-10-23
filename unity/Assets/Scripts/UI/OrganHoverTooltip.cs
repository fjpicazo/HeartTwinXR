using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Shows a small UI label with the friendly name of the heart segment the pointer is hovering.
/// Uses a physics raycast based on the current cursor (center locked cursor vs free mouse) to detect organs.
/// </summary>
public class OrganHoverTooltip : MonoBehaviour
{
    [Serializable]
    public struct NameOverride
    {
        public string rawName;
        public string displayName;
    }

    [Header("Scene References")]
    [SerializeField] private Camera targetCamera;
    [SerializeField] private TextMeshProUGUI tooltipLabel;
    [SerializeField] private CanvasGroup tooltipCanvasGroup;

    [Header("Behaviour")]
    [SerializeField, Tooltip("Additional overrides for raw object names → friendly label.")]
    private NameOverride[] explicitOverrides;
    [SerializeField, Range(0.05f, 0.5f)]
    private float lingerSeconds = 0.18f;
    [SerializeField, Range(2f, 20f)]
    private float fadeSpeed = 10f;
    [SerializeField]
    private float raycastDistance = 100f;
    [SerializeField]
    private LayerMask raycastMask = Physics.DefaultRaycastLayers;

    private static readonly Dictionary<string, string> DefaultFriendlyNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "heart_myocardium", "Myocardium" },
            { "heart_atrium_left", "Left Atrium" },
            { "heart_atrium_right", "Right Atrium" },
            { "heart_ventricle_left", "Left Ventricle" },
            { "heart_ventricle_right", "Right Ventricle" },
            { "ascending_aorta", "Ascending Aorta" },
            { "aortic_arch", "Aortic Arch" },
            { "descending_aorta", "Descending Aorta" },
            { "aorta", "Aorta" },
            { "pulmonary_artery", "Pulmonary Artery" }
        };

    private static readonly HashSet<string> ExtraHeartTargets =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "aorta",
            "ascending_aorta",
            "aortic_arch",
            "descending_aorta",
            "pulmonary_artery"
        };

    private readonly Dictionary<string, string> friendlyNameLookup =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private RectTransform tooltipRect;
    private RectTransform canvasRect;
    private Canvas tooltipCanvas;
    private string currentLabel = "";
    private float visibleTimer;

    private static readonly TextInfo TitleCaser = CultureInfo.InvariantCulture.TextInfo;

    private void Awake()
    {
        BuildFriendlyLookup();

        if (targetCamera == null)
            targetCamera = Camera.main;

        if (tooltipCanvasGroup == null)
            tooltipCanvasGroup = GetComponentInChildren<CanvasGroup>();

        if (tooltipLabel != null)
        {
            tooltipRect = tooltipLabel.rectTransform;
            tooltipCanvas = tooltipLabel.canvas;
            if (tooltipCanvas != null)
                canvasRect = tooltipCanvas.transform as RectTransform;
        }

        HideImmediate();
    }

    private void Update()
    {
        if (targetCamera == null || tooltipLabel == null || tooltipCanvasGroup == null)
            return;

        bool hasHover = TryResolveHover(out string label, out Vector3 screenPoint);

        if (hasHover)
        {
            if (!string.Equals(currentLabel, label, StringComparison.Ordinal))
            {
                currentLabel = label;
                tooltipLabel.text = label;
            }

            PositionTooltip(screenPoint);
            visibleTimer = lingerSeconds;
        }
        else
        {
            visibleTimer = Mathf.Max(0f, visibleTimer - Time.deltaTime);
            if (visibleTimer == 0f && tooltipCanvasGroup.alpha <= 0.01f && !string.IsNullOrEmpty(currentLabel))
            {
                currentLabel = "";
                tooltipLabel.text = "";
            }
        }

        float targetAlpha = visibleTimer > 0f ? 1f : 0f;
        tooltipCanvasGroup.alpha = Mathf.MoveTowards(
            tooltipCanvasGroup.alpha,
            targetAlpha,
            fadeSpeed * Time.deltaTime
        );

        tooltipCanvasGroup.blocksRaycasts = false;
        tooltipCanvasGroup.interactable = false;
    }

    private bool TryResolveHover(out string label, out Vector3 screenPoint)
    {
        label = string.Empty;
        screenPoint = Vector3.zero;

        Ray ray = BuildPointerRay();
        if (!Physics.Raycast(ray, out RaycastHit hit, raycastDistance, raycastMask, QueryTriggerInteraction.Ignore))
            return false;

        CTRowHolder holder = hit.collider.GetComponentInParent<CTRowHolder>();
        if (holder == null)
            return false;

        string rawName = holder.gameObject.name;
        if (!IsHeartSegment(rawName))
            return false;

        label = ResolveFriendlyName(rawName);
        screenPoint = targetCamera.WorldToScreenPoint(hit.point);
        return !string.IsNullOrEmpty(label);
    }

    private Ray BuildPointerRay()
    {
        Vector2 screenPoint;
        bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;
        if (!cursorLocked && Mouse.current != null)
        {
            screenPoint = Mouse.current.position.ReadValue();
        }
        else
        {
            screenPoint = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        }
        return targetCamera.ScreenPointToRay(screenPoint);
    }

    private void PositionTooltip(Vector3 screenPoint)
    {
        if (tooltipRect == null || canvasRect == null)
            return;

        Canvas canvas = tooltipCanvas ?? tooltipLabel.canvas;
        if (canvas == null)
            return;

        Camera canvasCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect,
                screenPoint,
                canvasCamera,
                out Vector2 anchored))
        {
            tooltipRect.anchoredPosition = anchored;
        }
    }

    private void BuildFriendlyLookup()
    {
        friendlyNameLookup.Clear();
        foreach (var pair in DefaultFriendlyNames)
        {
            friendlyNameLookup[pair.Key] = pair.Value;
        }

        if (explicitOverrides == null)
            return;

        foreach (var entry in explicitOverrides)
        {
            if (string.IsNullOrWhiteSpace(entry.rawName) || string.IsNullOrWhiteSpace(entry.displayName))
                continue;

            friendlyNameLookup[entry.rawName.Trim()] = entry.displayName.Trim();
        }
    }

    private string ResolveFriendlyName(string rawName)
    {
        if (string.IsNullOrEmpty(rawName))
            return string.Empty;

        if (friendlyNameLookup.TryGetValue(rawName, out string friendly))
            return friendly;

        string cleaned = rawName.Replace('_', ' ');
        if (cleaned.StartsWith("heart ", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.Substring("heart ".Length);
        cleaned = cleaned.Trim();
        if (string.IsNullOrEmpty(cleaned))
            cleaned = rawName;

        return TitleCaser.ToTitleCase(cleaned.ToLowerInvariant());
    }

    private static bool IsHeartSegment(string rawName)
    {
        if (string.IsNullOrEmpty(rawName))
            return false;

        string lower = rawName.ToLowerInvariant();
        if (lower.Contains("heart"))
            return true;

        return ExtraHeartTargets.Contains(lower);
    }

    private void HideImmediate()
    {
        if (tooltipCanvasGroup != null)
            tooltipCanvasGroup.alpha = 0f;
        if (tooltipLabel != null)
            tooltipLabel.text = "";
        visibleTimer = 0f;
        currentLabel = "";
    }
}
