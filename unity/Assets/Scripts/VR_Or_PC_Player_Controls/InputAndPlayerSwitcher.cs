using UnityEngine;
using UnityEngine.InputSystem.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.Management;
using System.Collections;

public class InputAndPlayerSwitcher : MonoBehaviour
{
    public GameObject pcPlayer;
    public GameObject vrPlayer;

    public XRUIInputModule xrInputModule;
    public InputSystemUIInputModule pcInputModule;

    public float timeoutSeconds = 5f;

    void Start()
    {
        StartCoroutine(InitializeXRAndSwitch());
    }

    private IEnumerator InitializeXRAndSwitch()
    {
        Debug.Log("⏳ Initializing XR Loader...");
        var manager = XRGeneralSettings.Instance.Manager;

        yield return null; // Wait a frame to ensure system is ready

        if (!manager.isInitializationComplete && manager.activeLoader == null)
        {
            yield return manager.InitializeLoader();
        }

        float elapsed = 0f;
        bool isVR = false;

        while (elapsed < timeoutSeconds)
        {
            if (manager.isInitializationComplete && manager.activeLoader != null)
            {
                Debug.Log("✅ XR Loader initialized.");
                isVR = true;
                break;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (isVR)
        {
            Debug.Log("✅ Attempting to start XR subsystems...");
            try
            {
                manager.StartSubsystems();
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("⚠️ Could not start XR subsystems: " + ex.Message);
            }
            EnableVRMode();
        }
        else
        {
            Debug.Log("❌ XR not detected. Enabling PC mode.");
            EnablePCMode();
        }
    }

    private void EnableVRMode()
    {
        vrPlayer?.SetActive(true);
        pcPlayer?.SetActive(false);
        CameraProxy.Instance.assignedCamera = vrPlayer?.GetComponentInChildren<Camera>(true);
        ToggleAudioListeners(vrPlayer, pcPlayer);

        if (xrInputModule != null) xrInputModule.enabled = true;
        if (pcInputModule != null) pcInputModule.enabled = false;
    }

    private void EnablePCMode()
    {
        vrPlayer?.SetActive(false);
        pcPlayer?.SetActive(true);
        CameraProxy.Instance.assignedCamera = pcPlayer?.GetComponentInChildren<Camera>(true);
        ToggleAudioListeners(pcPlayer, vrPlayer);

        if (xrInputModule != null) xrInputModule.enabled = false;
        if (pcInputModule != null) pcInputModule.enabled = true;
    }

    private void ToggleAudioListeners(GameObject activePlayer, GameObject inactivePlayer)
    {
        // Enable AudioListener on active player
        var activeListener = activePlayer?.GetComponentInChildren<AudioListener>(true);
        if (activeListener != null) activeListener.enabled = true;

        // Disable AudioListener on inactive player
        var inactiveListener = inactivePlayer?.GetComponentInChildren<AudioListener>(true);
        if (inactiveListener != null) inactiveListener.enabled = false;
    }
}