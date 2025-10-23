/*
README - ToastNotificationController
1. Drop the `ToastNotificationCanvas` prefab into a scene (ideally under the existing UI hierarchy).
2. Wire the serialized references (CanvasGroup + TMP text); the prefab is prewired out of the box.
3. Access it via `ToastNotificationController.Instance.ShowToast("Saved screenshot")`.
4. Intended call sites: Measure, Slice, Screenshot tools (hook into their success/error callbacks).
5. VR support is automatic: when the player switches to VR the canvas is re-parented under the active headset camera and rendered in world space.
*/

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

[DisallowMultipleComponent]
[AddComponentMenu("UI/Toast Notification Controller")]
public class ToastNotificationController : MonoBehaviour
{
    public static ToastNotificationController Instance { get; private set; }

    [Header("Toast References")]
    [SerializeField] private CanvasGroup toastCanvasGroup;
    [SerializeField] private RectTransform toastPanel;
    [SerializeField] private TextMeshProUGUI toastText;

    [Header("Timing")]
    [SerializeField, Min(0f)] private float fadeSeconds = 0.25f;
    [SerializeField, Min(0f)] private float defaultVisibleSeconds = 2f;

    [Header("Layout")]
    [SerializeField, Min(0f)] private float maxToastWidth = 520f;
    [SerializeField] private Vector2 panelPadding = new Vector2(48f, 36f);

    [Header("VR Support")]
    [SerializeField] private bool enableVrSupport = true;
    [SerializeField] private InputAndPlayerSwitcher playerSwitcher;
    [SerializeField, Tooltip("Meters in front of the VR camera to place the toast.")]
    private float vrCanvasDistance = 1.25f;
    [SerializeField, Tooltip("Additional offset applied after positioning the canvas the specified distance forward.")]
    private Vector3 vrCanvasOffset = new Vector3(0f, -0.15f, 0f);
    [SerializeField, Tooltip("Uniform scale applied to the world-space canvas in VR.")]
    private float vrCanvasScale = 0.0012f;

    private Coroutine activeRoutine;
    private RectTransform textRect;
    private Canvas rootCanvas;
    private Transform canvasTransform;
    private Transform originalParent;
    private Vector3 originalLocalPosition;
    private Quaternion originalLocalRotation;
    private Vector3 originalLocalScale;
    private RenderMode originalRenderMode = RenderMode.ScreenSpaceOverlay;
    private Camera originalCanvasCamera;
    private GraphicRaycaster graphicRaycaster;
    private TrackedDeviceGraphicRaycaster trackedRaycaster;
    private InputAndPlayerSwitcher.PlayerMode cachedMode = InputAndPlayerSwitcher.PlayerMode.Unknown;
    private bool isInitialized;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        ValidateBindings();
        textRect = toastText != null ? toastText.rectTransform : null;
        HideImmediate();
        CacheCanvasDefaults();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void OnDisable()
    {
        if (playerSwitcher != null)
            playerSwitcher.PlayerModeChanged -= HandlePlayerModeChanged;

        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        HideImmediate();
    }

    private void OnEnable()
    {
        if (!enableVrSupport)
            return;

        if (playerSwitcher == null)
            playerSwitcher = FindObjectOfType<InputAndPlayerSwitcher>();

        if (playerSwitcher != null)
        {
            playerSwitcher.PlayerModeChanged += HandlePlayerModeChanged;
            HandlePlayerModeChanged(playerSwitcher.CurrentMode);
        }
        else
        {
            HandlePlayerModeChanged(InputAndPlayerSwitcher.PlayerMode.PC);
        }
    }

    /// <summary>
    /// Displays a toast message for <paramref name="seconds"/> (defaults to <see cref="defaultVisibleSeconds"/>).
    /// </summary>
    public void ShowToast(string message, float seconds = 2f)
    {
        // 💡 Future VR hook: Replace screen-space anchoring here when we add XR/world overlays.
        if (string.IsNullOrWhiteSpace(message))
            return;

        if (!ValidateBindings())
            return;

        EnsureCanvasForCurrentMode();

        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        float duration = seconds > 0f ? seconds : defaultVisibleSeconds;

        toastPanel.gameObject.SetActive(true);
        toastText.text = message;
        AdjustPanelSize(message);
        activeRoutine = StartCoroutine(RunToast(duration));
    }

    public bool IsVisible => toastPanel != null && toastPanel.gameObject.activeSelf && toastCanvasGroup.alpha > 0f;

    private IEnumerator RunToast(float holdSeconds)
    {
        yield return Fade(0f, 1f);

        float elapsed = 0f;
        while (elapsed < holdSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        yield return Fade(1f, 0f);

        HideImmediate();
        activeRoutine = null;
    }

    private IEnumerator Fade(float from, float to)
    {
        if (Mathf.Approximately(fadeSeconds, 0f))
        {
            toastCanvasGroup.alpha = to;
            yield break;
        }

        toastCanvasGroup.alpha = from;
        float elapsed = 0f;

        while (elapsed < fadeSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / fadeSeconds);
            toastCanvasGroup.alpha = Mathf.Lerp(from, to, t);
            yield return null;
        }

        toastCanvasGroup.alpha = to;
    }

    private bool ValidateBindings()
    {
        if (toastCanvasGroup == null || toastPanel == null || toastText == null)
        {
            Debug.LogWarning("ToastNotificationController is missing serialized references.");
            return false;
        }

        toastCanvasGroup.blocksRaycasts = false;
        toastCanvasGroup.interactable = false;
        return true;
    }

    private void AdjustPanelSize(string message)
    {
        if (toastPanel == null || toastText == null)
            return;

        if (textRect == null)
            textRect = toastText.rectTransform;

        float contentWidth = Mathf.Max(0f, maxToastWidth - panelPadding.x);
        Vector2 preferred = toastText.GetPreferredValues(message, contentWidth, Mathf.Infinity);

        toastPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, maxToastWidth);
        toastPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, preferred.y + panelPadding.y);

        if (textRect != null)
        {
            textRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, contentWidth);
            textRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, preferred.y);
        }
    }

    private void HideImmediate()
    {
        if (toastCanvasGroup != null)
            toastCanvasGroup.alpha = 0f;

        if (toastPanel != null)
            toastPanel.gameObject.SetActive(false);
    }

    private void CacheCanvasDefaults()
    {
        if (isInitialized)
            return;

        rootCanvas = toastCanvasGroup != null
            ? toastCanvasGroup.GetComponentInParent<Canvas>()
            : GetComponentInParent<Canvas>();

        if (rootCanvas == null)
            return;

        canvasTransform = rootCanvas.transform;
        originalParent = canvasTransform.parent;
        originalLocalPosition = canvasTransform.localPosition;
        originalLocalRotation = canvasTransform.localRotation;
        originalLocalScale = canvasTransform.localScale;
        originalRenderMode = rootCanvas.renderMode;
        originalCanvasCamera = rootCanvas.worldCamera;
        graphicRaycaster = rootCanvas.GetComponent<GraphicRaycaster>();
        trackedRaycaster = rootCanvas.GetComponent<TrackedDeviceGraphicRaycaster>();
        isInitialized = true;
    }

    private void HandlePlayerModeChanged(InputAndPlayerSwitcher.PlayerMode mode)
    {
        if (!enableVrSupport)
            return;

        if (mode == cachedMode)
        {
            if (mode == InputAndPlayerSwitcher.PlayerMode.VR)
                ConfigureCanvasForVR();
            return;
        }

        cachedMode = mode;

        if (mode == InputAndPlayerSwitcher.PlayerMode.VR)
        {
            ConfigureCanvasForVR();
        }
        else
        {
            RestoreCanvasToScreenSpace();
        }
    }

    private void EnsureCanvasForCurrentMode()
    {
        if (!enableVrSupport)
            return;

        if (playerSwitcher == null)
            playerSwitcher = FindObjectOfType<InputAndPlayerSwitcher>();

        var mode = playerSwitcher != null ? playerSwitcher.CurrentMode : InputAndPlayerSwitcher.PlayerMode.PC;
        HandlePlayerModeChanged(mode);
    }

    private void ConfigureCanvasForVR()
    {
        CacheCanvasDefaults();

        if (rootCanvas == null)
            return;

        var activeCamera = CameraProxy.Instance != null ? CameraProxy.Instance.GetCamera() : null;
        if (activeCamera == null)
        {
            Debug.LogWarning("[Toast] Cannot enter VR layout because no active camera is available from CameraProxy.");
            return;
        }

        if (canvasTransform != null)
        {
            if (canvasTransform.parent != activeCamera.transform)
                canvasTransform.SetParent(activeCamera.transform, false);

            canvasTransform.localPosition = Vector3.forward * vrCanvasDistance + vrCanvasOffset;
            canvasTransform.localRotation = Quaternion.identity;
            canvasTransform.localScale = Vector3.one * vrCanvasScale;
        }

        rootCanvas.renderMode = RenderMode.WorldSpace;
        rootCanvas.worldCamera = activeCamera;

        if (graphicRaycaster != null)
            graphicRaycaster.ignoreReversedGraphics = true;

        if (trackedRaycaster == null)
            trackedRaycaster = rootCanvas.GetComponent<TrackedDeviceGraphicRaycaster>();

        if (trackedRaycaster == null)
            trackedRaycaster = rootCanvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();

        trackedRaycaster.enabled = true;
    }

    private void RestoreCanvasToScreenSpace()
    {
        CacheCanvasDefaults();

        if (rootCanvas == null || canvasTransform == null)
            return;

        if (originalParent != null)
            canvasTransform.SetParent(originalParent, false);

        canvasTransform.localPosition = originalLocalPosition;
        canvasTransform.localRotation = originalLocalRotation;
        canvasTransform.localScale = originalLocalScale;

        rootCanvas.renderMode = originalRenderMode;
        rootCanvas.worldCamera = originalCanvasCamera;

        if (trackedRaycaster != null)
            trackedRaycaster.enabled = false;
    }
}
