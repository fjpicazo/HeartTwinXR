using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

[AddComponentMenu("Onboarding/Tutorial Manager")]
[DisallowMultipleComponent]
public class OnboardingTutorialManager : MonoBehaviour
{
    [Header("Mode Detection")]
    [SerializeField] private InputAndPlayerSwitcher playerSwitcher;

    [Header("Tutorial Content")]
    [SerializeField] private OnboardingSequence pcSequence;
    [SerializeField] private OnboardingSequence vrSequence;

    [Header("Behavior")]
    [SerializeField] private bool autoStartOnFirstLaunch = true;
    [SerializeField] private bool showOnEveryLaunch = false;
    [SerializeField] private string playerPrefsKey = "OnboardingCompleted";
    [SerializeField, Min(0f)] private float fadeSeconds = 0.35f;
    [SerializeField, Tooltip("Meters in front of the HMD the onboarding card should appear.")]
    private float vrCanvasDistance = 1.4f;
    [SerializeField] private float vrCanvasScale = 0.0012f;

    [Header("Layout")]
    [SerializeField] private Vector2 panelSize = new Vector2(1080f, 640f);
    [SerializeField] private Color panelColor = new Color(0.07f, 0.09f, 0.12f, 0.95f);
    [SerializeField] private Color buttonColor = new Color(0.2f, 0.33f, 0.56f, 0.95f);
    [SerializeField] private Color secondaryButtonColor = new Color(0.12f, 0.18f, 0.27f, 0.9f);

    private Canvas tutorialCanvas;
    private CanvasGroup canvasGroup;
    private RectTransform panelRoot;
    private RectTransform contentRoot;
    private TextMeshProUGUI titleLabel;
    private TextMeshProUGUI bodyLabel;
    private Image illustrationImage;
    private LayoutElement illustrationLayout;
    private TextMeshProUGUI stepCounterLabel;
    private Button nextButton;
    private TextMeshProUGUI nextButtonLabel;
    private Button backButton;
    private Button skipButton;

    private enum ButtonAnchor
    {
        Left,
        Center,
        Right
    }

    private OnboardingSequence activeSequence;
    private int activeStepIndex = -1;
    private bool isRunning;
    private bool isVrMode;
    private bool cursorCaptured;
    private CursorLockMode cachedLockMode;
    private bool cachedCursorVisible;
    private Coroutine fadeRoutine;
    private Camera trackedCamera;

    private void Awake()
    {
        if (playerSwitcher == null)
            playerSwitcher = FindObjectOfType<InputAndPlayerSwitcher>();

        if (pcSequence == null)
            pcSequence = Resources.Load<OnboardingSequence>("Onboarding/PCDefaultOnboarding");

        if (vrSequence == null)
            vrSequence = Resources.Load<OnboardingSequence>("Onboarding/VRDefaultOnboarding");

        EnsureEventSystem();
    }

    private void OnEnable()
    {
        if (playerSwitcher != null)
            playerSwitcher.PlayerModeChanged += HandlePlayerModeChanged;
    }

    private void OnDisable()
    {
        if (playerSwitcher != null)
            playerSwitcher.PlayerModeChanged -= HandlePlayerModeChanged;
    }

    private void Start()
    {
        if (!autoStartOnFirstLaunch)
            return;

        var initialMode = playerSwitcher != null ? playerSwitcher.CurrentMode : InputAndPlayerSwitcher.PlayerMode.Unknown;
        TryAutoStart(initialMode);
    }

    private void HandlePlayerModeChanged(InputAndPlayerSwitcher.PlayerMode mode)
    {
        if (!autoStartOnFirstLaunch || isRunning)
            return;

        TryAutoStart(mode);
    }

    private void TryAutoStart(InputAndPlayerSwitcher.PlayerMode mode)
    {
        if (!showOnEveryLaunch && PlayerPrefs.GetInt(playerPrefsKey, 0) == 1)
            return;

        if (mode == InputAndPlayerSwitcher.PlayerMode.Unknown)
            return;

        BeginTutorial(mode);
    }

    /// <summary>
    /// Manually starts the onboarding flow (e.g., hooked to a button in settings).
    /// </summary>
    public void BeginTutorial(InputAndPlayerSwitcher.PlayerMode modeOverride = InputAndPlayerSwitcher.PlayerMode.Unknown)
    {
        if (isRunning)
            return;

        InputAndPlayerSwitcher.PlayerMode mode = modeOverride;
        if (mode == InputAndPlayerSwitcher.PlayerMode.Unknown)
        {
            if (playerSwitcher != null && playerSwitcher.CurrentMode != InputAndPlayerSwitcher.PlayerMode.Unknown)
                mode = playerSwitcher.CurrentMode;
            else
                mode = InputAndPlayerSwitcher.PlayerMode.PC; // default fallback
        }

        activeSequence = DetermineSequence(mode);
        if (activeSequence == null || activeSequence.Steps == null || activeSequence.Steps.Count == 0)
        {
            Debug.LogWarning("[Onboarding] No steps configured for onboarding. Provide a sequence via inspector or Resources.");
            return;
        }

        BuildUi(mode == InputAndPlayerSwitcher.PlayerMode.VR);
        isRunning = true;
        isVrMode = mode == InputAndPlayerSwitcher.PlayerMode.VR;
        activeStepIndex = -1;
        ShowStep(0, true);

        if (fadeSeconds > 0f)
        {
            if (fadeRoutine != null)
                StopCoroutine(fadeRoutine);
            fadeRoutine = StartCoroutine(FadeCanvas(0f, 1f));
        }
        else
        {
            canvasGroup.alpha = 1f;
        }

        if (!isVrMode)
            CaptureCursor();
    }

    /// <summary>
    /// Resets the persistent onboarding flag so that the tutorial will run again on next launch.
    /// </summary>
    public void ResetProgressFlag()
    {
        PlayerPrefs.DeleteKey(playerPrefsKey);
        PlayerPrefs.Save();
    }

    private OnboardingSequence DetermineSequence(InputAndPlayerSwitcher.PlayerMode mode)
    {
        switch (mode)
        {
            case InputAndPlayerSwitcher.PlayerMode.VR:
                return vrSequence != null && vrSequence.Steps.Count > 0 ? vrSequence : pcSequence;
            case InputAndPlayerSwitcher.PlayerMode.PC:
                return pcSequence;
            default:
                return pcSequence != null ? pcSequence : vrSequence;
        }
    }

    private void BuildUi(bool vrMode)
    {
        DestroyExistingCanvas();

        string canvasName = vrMode ? "VR Onboarding Canvas" : "PC Onboarding Canvas";
        GameObject canvasGo = new GameObject(canvasName, typeof(RectTransform));
        tutorialCanvas = canvasGo.AddComponent<Canvas>();
        canvasGroup = canvasGo.AddComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = true;
        canvasGroup.blocksRaycasts = true;

        if (vrMode)
        {
            tutorialCanvas.renderMode = RenderMode.WorldSpace;
            trackedCamera = ResolveActiveCamera();
            if (trackedCamera != null)
            {
                canvasGo.transform.SetParent(trackedCamera.transform, false);
                canvasGo.transform.localPosition = new Vector3(0f, 0f, vrCanvasDistance);
                canvasGo.transform.localRotation = Quaternion.identity;
            }
            tutorialCanvas.worldCamera = trackedCamera;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 320f;
            scaler.referencePixelsPerUnit = 100f;
            canvasGo.transform.localScale = Vector3.one * vrCanvasScale;
            canvasGo.AddComponent<GraphicRaycaster>();
            if (canvasGo.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
                canvasGo.AddComponent<TrackedDeviceGraphicRaycaster>();
        }
        else
        {
            tutorialCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
        }

        panelRoot = BuildPanel(tutorialCanvas.transform as RectTransform);
        ConfigureContent(panelRoot);
        ConfigureButtons(panelRoot);
    }

    private RectTransform BuildPanel(RectTransform parent)
    {
        GameObject panelGo = new GameObject("OnboardingPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform panelRect = panelGo.GetComponent<RectTransform>();
        panelRect.SetParent(parent, false);
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.sizeDelta = panelSize;
        panelRect.anchoredPosition = Vector2.zero;

        Image panelImage = panelGo.GetComponent<Image>();
        panelImage.color = panelColor;
        panelImage.raycastTarget = true;

        return panelRect;
    }

    private void ConfigureContent(RectTransform panelRect)
    {
        GameObject counterGo = new GameObject("StepCounter", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform counterRect = counterGo.GetComponent<RectTransform>();
        counterRect.SetParent(panelRect, false);
        counterRect.anchorMin = new Vector2(0.5f, 0f);
        counterRect.anchorMax = new Vector2(0.5f, 0f);
        counterRect.pivot = new Vector2(0.5f, 0f);
        counterRect.anchoredPosition = new Vector2(0f, 116f);
        counterRect.sizeDelta = new Vector2(240f, 36f);
        stepCounterLabel = counterGo.GetComponent<TextMeshProUGUI>();
        stepCounterLabel.fontSize = 24f;
        stepCounterLabel.alignment = TextAlignmentOptions.Center;
        stepCounterLabel.color = new Color(0.8f, 0.86f, 0.97f);

        GameObject contentGo = new GameObject("Content", typeof(RectTransform));
        contentRoot = contentGo.GetComponent<RectTransform>();
        contentRoot.SetParent(panelRect, false);
        contentRoot.anchorMin = new Vector2(0f, 0f);
        contentRoot.anchorMax = new Vector2(1f, 1f);
        contentRoot.offsetMin = new Vector2(48f, 160f);
        contentRoot.offsetMax = new Vector2(-48f, -48f);

        VerticalLayoutGroup layoutGroup = contentGo.AddComponent<VerticalLayoutGroup>();
        layoutGroup.spacing = 24f;
        layoutGroup.childAlignment = TextAnchor.UpperLeft;
        layoutGroup.childControlHeight = true;
        layoutGroup.childControlWidth = true;
        layoutGroup.childForceExpandHeight = false;
        layoutGroup.childForceExpandWidth = true;

        // Title
        GameObject titleGo = new GameObject("Title", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform titleRect = titleGo.GetComponent<RectTransform>();
        titleRect.SetParent(contentRoot, false);
        titleLabel = titleGo.GetComponent<TextMeshProUGUI>();
        titleLabel.fontSize = 48f;
        titleLabel.fontWeight = FontWeight.Bold;
        titleLabel.alignment = TextAlignmentOptions.Left;
        titleLabel.color = Color.white;
        var titleLayout = titleGo.AddComponent<LayoutElement>();
        titleLayout.minHeight = 72f;

        // Body
        GameObject bodyGo = new GameObject("Body", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform bodyRect = bodyGo.GetComponent<RectTransform>();
        bodyRect.SetParent(contentRoot, false);
        bodyLabel = bodyGo.GetComponent<TextMeshProUGUI>();
        bodyLabel.fontSize = 30f;
        bodyLabel.alignment = TextAlignmentOptions.TopLeft;
        bodyLabel.enableWordWrapping = true;
        bodyLabel.color = new Color(0.88f, 0.92f, 1f);
        bodyLabel.margin = new Vector4(0f, 0f, 0f, 0f);
        var bodyLayout = bodyGo.AddComponent<LayoutElement>();
        bodyLayout.minHeight = 240f;
        bodyLayout.flexibleHeight = 1f;

        // Illustration
        GameObject illustrationGo = new GameObject("Illustration", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform illustrationRect = illustrationGo.GetComponent<RectTransform>();
        illustrationRect.SetParent(contentRoot, false);
        illustrationImage = illustrationGo.GetComponent<Image>();
        illustrationImage.color = new Color(1f, 1f, 1f, 0.92f);
        illustrationImage.preserveAspect = true;
        illustrationLayout = illustrationGo.AddComponent<LayoutElement>();
        illustrationLayout.minHeight = 0f;
        illustrationLayout.preferredHeight = 240f;
        illustrationLayout.flexibleHeight = 0f;
        illustrationGo.SetActive(false);
    }

    private void ConfigureButtons(RectTransform panelRect)
    {
        GameObject rowGo = new GameObject("ButtonRow", typeof(RectTransform));
        RectTransform rowRect = rowGo.GetComponent<RectTransform>();
        rowRect.SetParent(panelRect, false);
        rowRect.anchorMin = new Vector2(0.5f, 0f);
        rowRect.anchorMax = new Vector2(0.5f, 0f);
        rowRect.pivot = new Vector2(0.5f, 0f);
        rowRect.anchoredPosition = new Vector2(0f, 40f);
        rowRect.sizeDelta = new Vector2(panelSize.x - 96f, 72f);

        const float spacing = 24f;
        Vector2 skipSize = new Vector2(180f, 72f);
        Vector2 backSize = new Vector2(180f, 72f);
        Vector2 nextSize = new Vector2(220f, 72f);

        skipButton = CreateButton("SkipButton", rowRect, ButtonAnchor.Left, 0f, skipSize, secondaryButtonColor, "Skip tutorial");
        nextButton = CreateButton("NextButton", rowRect, ButtonAnchor.Right, 0f, nextSize, buttonColor, "Next");
        backButton = CreateButton("BackButton", rowRect, ButtonAnchor.Right, nextSize.x + spacing, backSize, secondaryButtonColor, "Back");
        nextButtonLabel = nextButton.GetComponentInChildren<TextMeshProUGUI>();

        skipButton.onClick.AddListener(SkipTutorial);
        backButton.onClick.AddListener(GoToPreviousStep);
        nextButton.onClick.AddListener(AdvanceStep);
    }

    private Button CreateButton(string name, RectTransform parent, ButtonAnchor anchor, float horizontalOffset, Vector2 size, Color background, string label)
    {
        GameObject buttonGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        RectTransform rect = buttonGo.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = size;

        switch (anchor)
        {
            case ButtonAnchor.Left:
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = new Vector2(horizontalOffset, 0f);
                break;
            case ButtonAnchor.Right:
                rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
                rect.pivot = new Vector2(1f, 0.5f);
                rect.anchoredPosition = new Vector2(-horizontalOffset, 0f);
                break;
            default:
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(horizontalOffset, 0f);
                break;
        }

        Image bg = buttonGo.GetComponent<Image>();
        bg.color = background;

        Button button = buttonGo.GetComponent<Button>();
        button.transition = Selectable.Transition.ColorTint;
        var colors = button.colors;
        colors.fadeDuration = 0.08f;
        colors.highlightedColor = new Color(background.r * 1.1f, background.g * 1.1f, background.b * 1.1f, background.a);
        colors.pressedColor = new Color(background.r * 0.8f, background.g * 0.8f, background.b * 0.8f, background.a);
        button.colors = colors;

        GameObject labelGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        RectTransform labelRect = labelGo.GetComponent<RectTransform>();
        labelRect.SetParent(rect, false);
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;

        TextMeshProUGUI tmp = labelGo.GetComponent<TextMeshProUGUI>();
        tmp.text = label;
        tmp.fontSize = 28f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;

        return button;
    }

    private void ShowStep(int newIndex, bool forceRefresh = false)
    {
        if (activeSequence == null || activeSequence.Steps == null)
            return;

        if (newIndex < 0 || newIndex >= activeSequence.Steps.Count)
        {
            CompleteTutorial();
            return;
        }

        if (!forceRefresh && newIndex == activeStepIndex)
            return;

        activeStepIndex = newIndex;
        OnboardingStep step = activeSequence.Steps[newIndex];

        titleLabel.text = step.title;
        bodyLabel.text = step.body;

        if (step.illustration != null)
        {
            illustrationImage.sprite = step.illustration;
            illustrationImage.enabled = true;
            illustrationLayout.preferredHeight = Mathf.Max(240f, panelSize.y * 0.3f);
            illustrationImage.gameObject.SetActive(true);
        }
        else
        {
            illustrationImage.sprite = null;
            illustrationImage.enabled = false;
            illustrationImage.gameObject.SetActive(false);
            illustrationLayout.preferredHeight = 0f;
        }

        stepCounterLabel.text = $"Step {activeStepIndex + 1} of {activeSequence.Steps.Count}";

        bool hasPrevious = activeStepIndex > 0;
        backButton.interactable = hasPrevious;

        bool isLast = activeStepIndex == activeSequence.Steps.Count - 1;
        nextButtonLabel.text = isLast ? "Finish" : "Next";
    }

    private void AdvanceStep()
    {
        ShowStep(activeStepIndex + 1);
    }

    private void GoToPreviousStep()
    {
        if (activeStepIndex <= 0)
            return;

        ShowStep(activeStepIndex - 1);
    }

    private void SkipTutorial()
    {
        CompleteTutorial();
    }

    private void CompleteTutorial()
    {
        if (!showOnEveryLaunch)
        {
            PlayerPrefs.SetInt(playerPrefsKey, 1);
            PlayerPrefs.Save();
        }

        isRunning = false;
        if (!isVrMode)
            ReleaseCursor();

        if (fadeSeconds > 0f)
        {
            if (fadeRoutine != null)
                StopCoroutine(fadeRoutine);
            fadeRoutine = StartCoroutine(FadeCanvas(canvasGroup.alpha, 0f, true));
        }
        else
        {
            DestroyExistingCanvas();
        }
    }

    private IEnumerator FadeCanvas(float from, float to, bool destroyOnComplete = false)
    {
        canvasGroup.alpha = from;
        float elapsed = 0f;
        while (elapsed < fadeSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / fadeSeconds);
            canvasGroup.alpha = Mathf.Lerp(from, to, t);
            yield return null;
        }

        canvasGroup.alpha = to;
        fadeRoutine = null;

        if (destroyOnComplete)
            DestroyExistingCanvas();
    }

    private void DestroyExistingCanvas()
    {
        if (tutorialCanvas != null)
        {
            Destroy(tutorialCanvas.gameObject);
            tutorialCanvas = null;
            canvasGroup = null;
            panelRoot = null;
            contentRoot = null;
            titleLabel = null;
            bodyLabel = null;
            illustrationImage = null;
            illustrationLayout = null;
            stepCounterLabel = null;
            nextButton = null;
            nextButtonLabel = null;
            backButton = null;
            skipButton = null;
            trackedCamera = null;
        }
    }

    private Camera ResolveActiveCamera()
    {
        if (CameraProxy.Instance != null && CameraProxy.Instance.GetCamera() != null)
            return CameraProxy.Instance.GetCamera();

        if (playerSwitcher != null)
        {
            Camera candidate = playerSwitcher.vrPlayer != null
                ? playerSwitcher.vrPlayer.GetComponentInChildren<Camera>(true)
                : null;
            if (candidate != null)
                return candidate;
        }

        return Camera.main;
    }

    private void CaptureCursor()
    {
        if (cursorCaptured)
            return;

        cachedLockMode = Cursor.lockState;
        cachedCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        cursorCaptured = true;
    }

    private void ReleaseCursor()
    {
        if (!cursorCaptured)
            return;

        Cursor.lockState = cachedLockMode;
        Cursor.visible = cachedCursorVisible;
        cursorCaptured = false;
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        Debug.LogWarning("[Onboarding] No EventSystem found in the scene. UI buttons will not respond; add an EventSystem object to the scene to enable onboarding interactions.");
    }
}
