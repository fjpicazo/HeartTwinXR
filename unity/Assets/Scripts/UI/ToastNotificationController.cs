/*
README - ToastNotificationController
1. Drop the `ToastNotificationCanvas` prefab into a scene (ideally under the existing UI hierarchy).
2. Wire the serialized references (CanvasGroup + TMP text); the prefab is prewired out of the box.
3. Access it via `ToastNotificationController.Instance.ShowToast("Saved screenshot")`.
4. Intended call sites: Measure, Slice, Screenshot tools (hook into their success/error callbacks).
5. Future world-space/VR: replace the screen-space panel assignment in `ShowToast` with a XR overlay when we stand up that flow.
*/

using System.Collections;
using TMPro;
using UnityEngine;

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

    private Coroutine activeRoutine;
    private RectTransform textRect;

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
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void OnDisable()
    {
        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        HideImmediate();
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
}
