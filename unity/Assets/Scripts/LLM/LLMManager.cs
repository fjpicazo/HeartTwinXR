using UnityEngine;
using UnityEngine.Networking;
using System;
using System.Collections;
using System.Diagnostics;

using System.Linq;
using Debug = UnityEngine.Debug;



public class LLMManager : MonoBehaviour
{
    public static LLMManager Instance; // global singleton

    [Header("API Settings")]
    [SerializeField] private string apiUrl = "http://localhost:5000";
    [Tooltip("Your Gemini API key. Assign in Inspector or via environment variable.")]
    [SerializeField] private string geminiApiKey = "";

    [Header("Flask Editor Mode Settings")]
    public string pythonExeEditor = @"C:\Users\YourName\AppData\Local\Programs\Python\Python311\python.exe";
    public string flaskAppPathEditor = @"C:\path\to\your\flask_app.py";

    [Header("Flask Build/Exe Mode Settings")]
    [Tooltip("Path to the Flask EXE. Editable in Inspector.")]
    public string flaskExeBuild = @"D:\My Stuff\Coding\Senior-Design-Project\backend\heartBuddyFlaskAPI.exe";

    private Process flaskProcess;

    [Serializable]
    private class PromptData
    {
        public string prompt;
        public string apiKey; // 🔑 Gemini key
    }

    [Serializable]
    public class ResponseData
    {
        public string transcript;
        public string response;
        public string followUp1;
        public string followUp2;
    }

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    void Start()
    {
        LaunchFlask();
    }

    // ===================== Flask Launch =====================
    private void LaunchFlask()
    {
#if UNITY_EDITOR
        // Try EXE first
        if (!string.IsNullOrEmpty(flaskExeBuild))
        {
            if (TryLaunchExe(flaskExeBuild))
                return;
        }
        // Fallback to Python
        TryLaunchPython(pythonExeEditor, flaskAppPathEditor);
#else
        // Build/exe mode
        if (!string.IsNullOrEmpty(flaskExeBuild))
        {
            TryLaunchExe(flaskExeBuild);
        }
#endif
    }

    private bool TryLaunchExe(string exePath)
    {
        try
        {
            if (string.IsNullOrEmpty(exePath))
            {
                Debug.LogWarning("⚠️ Flask EXE path not set!");
                return false;
            }

            string exeName = System.IO.Path.GetFileNameWithoutExtension(exePath);

            // Kill any existing Flask EXE processes safely
            foreach (var proc in Process.GetProcessesByName(exeName))
            {
                try
                {
                    Debug.Log($"🛑 Killing existing Flask process: {proc.Id}");
                    proc.Kill(); // just kill, don’t wait
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"⚠️ Could not kill process {proc.Id}: {e.Message}");
                }
            }

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            flaskProcess = new Process { StartInfo = startInfo };

            flaskProcess.OutputDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    Debug.Log($"[Flask STDOUT] {e.Data}");
            };

            flaskProcess.ErrorDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    Debug.LogError($"[Flask STDERR] {e.Data}");
            };

            bool started = flaskProcess.Start();
            if (started)
            {
                flaskProcess.BeginOutputReadLine();
                flaskProcess.BeginErrorReadLine();
                Debug.Log($"🚀 Flask EXE launched successfully: {exePath}");
            }

            return started;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"⚠️ Failed to launch Flask EXE: {ex.Message}");
            return false;
        }
    }

    private void TryLaunchPython(string pythonExe, string scriptPath)
    {
        try
        {
            if (string.IsNullOrEmpty(pythonExe) || string.IsNullOrEmpty(scriptPath))
            {
                Debug.LogWarning("⚠️ Python EXE path or script path is not set!");
                return;
            }

            Debug.Log($"📂 Attempting to launch Flask via Python: {pythonExe} {scriptPath}");

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = pythonExe,
                Arguments = $"\"{scriptPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            flaskProcess = new Process { StartInfo = startInfo };

            flaskProcess.OutputDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    Debug.Log($"[Flask STDOUT] {e.Data}");
            };

            flaskProcess.ErrorDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    Debug.LogError($"[Flask STDERR] {e.Data}");
            };

            flaskProcess.Start();
            flaskProcess.BeginOutputReadLine();
            flaskProcess.BeginErrorReadLine();

            Debug.Log($"🚀 Flask Python server launched: {pythonExe} {scriptPath}");
        }
        catch (Exception ex)
        {
            Debug.LogError($"❌ Failed to launch Flask via Python: {ex.Message}");
        }
    }

    // ===================== Cleanup =====================
    void OnApplicationQuit()
    {
        CleanupFlaskProcess();
    }

    private void CleanupFlaskProcess()
    {
        if (flaskProcess != null)
        {
            try
            {
                if (!flaskProcess.HasExited)
                {
                    Debug.Log("🛑 Killing Flask process...");
                    try { flaskProcess.Kill(); } catch (Exception e)
                    {
                        Debug.LogWarning("⚠️ Could not kill Flask process: " + e.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("⚠️ Error checking Flask process state: " + ex.Message);
            }
            finally
            {
                try { flaskProcess.Dispose(); } catch { }
                flaskProcess = null;
            }

            Debug.Log("🛑 Flask server stopped.");
        }
    }

    // ===================== API Requests =====================
    public void AskLLMWithText(string prompt, Action<string, string, string, string> response)
    {
        if (string.IsNullOrEmpty(geminiApiKey))
            Debug.LogWarning("⚠️ Gemini API key not set! Set it in the Inspector.");

        string jsonPrompt = JsonUtility.ToJson(new PromptData { prompt = prompt, apiKey = geminiApiKey });
        UnityWebRequest request = new UnityWebRequest(apiUrl + "/ask", "POST");
        byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPrompt);
        request.uploadHandler = new UploadHandlerRaw(bodyRaw);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");

        StartCoroutine(SendRequest(request, response));
    }

    public void AskLLMWithAudio(byte[] audioData, Action<string, string, string, string> response)
    {
        if (audioData == null)
        {
            Debug.LogWarning("No audio data provided.");
            response?.Invoke(null, "Error: No audio data", null, null);
            return;
        }

        UnityWebRequest request = new UnityWebRequest(apiUrl + "/audio", "POST");
        request.uploadHandler = new UploadHandlerRaw(audioData);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "audio/wav");

        Debug.Log("🎙️ Sent wav audio data to " + apiUrl + "/audio");
        StartCoroutine(SendRequest(request, response));
    }

    private IEnumerator SendRequest(UnityWebRequest request, Action<string, string, string, string> response)
    {
        yield return request.SendWebRequest();

        string result = request.downloadHandler.text;

        if (request.result == UnityWebRequest.Result.ConnectionError || request.result == UnityWebRequest.Result.ProtocolError)
        {
            Debug.LogError($"❌ HTTP Error: {request.responseCode} - {request.error}");
            Debug.LogError($"❌ Server Response: {result}");
            response?.Invoke(null, "Error: " + result, null, null);
        }
        else
        {
            Debug.Log($"✅ Raw JSON: {result}");
            ResponseData parsed = JsonUtility.FromJson<ResponseData>(result);
            if (parsed != null && !string.IsNullOrEmpty(parsed.response))
            {
                response?.Invoke(parsed.transcript, parsed.response, parsed.followUp1, parsed.followUp2);
            }
            else
            {
                Debug.Log("❌ Failed to parse JSON or 'response' field is empty");
                response?.Invoke(null, "Error: Invalid response format", null, null);
            }
        }
    }
}
