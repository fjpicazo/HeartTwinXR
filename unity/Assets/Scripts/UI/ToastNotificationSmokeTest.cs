using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Quick smoke test helper for triggering toast notifications without wiring up tool flows.
/// </summary>
[AddComponentMenu("UI/Toast Notification Smoke Test")]
public class ToastNotificationSmokeTest : MonoBehaviour
{
#if UNITY_EDITOR
    [Header("Editor Utilities")]
    [SerializeField] private bool autoPlayOnEnterPlayMode = true;
    [SerializeField, Min(0f)] private float autoSequenceDelay = 0.6f;
#endif

    [Header("Keyboard Shortcuts (New Input System)")]
    [SerializeField] private Key infoKey = Key.F1;
    [SerializeField] private Key successKey = Key.F2;
    [SerializeField] private Key errorKey = Key.F3;

    private InputAction infoAction;
    private InputAction successAction;
    private InputAction errorAction;

    private void OnEnable()
    {
        SetupActions();
#if UNITY_EDITOR
        if (Application.isPlaying && autoPlayOnEnterPlayMode)
            StartCoroutine(RunAutoSequence());
#endif
    }

    private void OnDisable()
    {
        TeardownActions();
    }

    private void SetupActions()
    {
        TeardownActions();
        infoAction = CreateKeyAction("ToastInfo", infoKey, () => TriggerToast("Sample info toast (F1)", 2f));
        successAction = CreateKeyAction("ToastSuccess", successKey, () => TriggerToast("✅ Success toast sample (F2)", 2.5f));
        errorAction = CreateKeyAction("ToastError", errorKey, () => TriggerToast("⚠️ Error toast sample (F3)", 3f));
    }

    private void TeardownActions()
    {
        DisposeAction(infoAction);
        DisposeAction(successAction);
        DisposeAction(errorAction);
        infoAction = successAction = errorAction = null;
    }

    private InputAction CreateKeyAction(string name, Key key, System.Action callback)
    {
        if (key == Key.None || callback == null)
            return null;

        var keyboard = Keyboard.current;
        if (keyboard == null)
        {
            Debug.LogWarning("ToastNotificationSmokeTest requires a keyboard device (Input System).");
            return null;
        }

        var control = keyboard[key];
        if (control == null)
        {
            Debug.LogWarning($"ToastNotificationSmokeTest could not find key binding for {key}.");
            return null;
        }

        var action = new InputAction(name, InputActionType.Button);
        action.AddBinding(control.path);
        action.performed += _ => callback();
        action.Enable();
        return action;
    }

    private void DisposeAction(InputAction action)
    {
        if (action == null)
            return;

        action.Disable();
        action.Dispose();
    }

#if UNITY_EDITOR
    private IEnumerator RunAutoSequence()
    {
        yield return null;
        TriggerToast("Sample info toast (auto)", 2f);
        yield return new WaitForSecondsRealtime(autoSequenceDelay);
        TriggerToast("✅ Sample success toast (auto)", 2.5f);
        yield return new WaitForSecondsRealtime(autoSequenceDelay);
        TriggerToast("⚠️ Sample error toast (auto)", 3f);
    }
#endif

    private void TriggerToast(string message, float duration)
    {
        var controller = ToastNotificationController.Instance;
        if (controller == null)
        {
            Debug.LogWarning("ToastNotificationSmokeTest could not locate ToastNotificationController in the scene.");
            return;
        }

        controller.ShowToast(message, duration);
    }
}
