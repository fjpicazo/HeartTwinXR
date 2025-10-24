using UnityEngine;
using UnityEngine.Networking;
using System;
using System.Collections;
using System.Diagnostics;
using System.Text;
using Debug = UnityEngine.Debug;

public class LLMManager : MonoBehaviour
{
    public static LLMManager Instance; // global singleton

    [Header("API Settings")]
    [SerializeField] private string apiUrl = "http://localhost:5000"; // your Flask
    [Tooltip("Your Gemini API key. Assign in Inspector or via environment variable.")]
    [SerializeField] private string geminiApiKey = "";

    [Tooltip("Official Gemini model used for fallback (e.g., gemini-1.5-flash, gemini-1.5-pro, gemini-2.5-pro).")]
    [SerializeField] private string geminiModel = "gemini-1.5-flash";

    [Header("System Instruction (for Gemini fallback)")]
    [TextArea(3, 8)]
    [SerializeField] private string systemInstruction =
        "You are Heart Buddy, an AI expert in heart anatomy and congenital defects. "
      + "Explain concepts clearly for use in medical education and VR simulation. "
      + "Be accurate, concise, and clinically useful.";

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
        public string apiKey; // 🔑 Gemini key (optional passthrough)
    }

    [Serializable]
    public class ResponseData
    {
        public string transcript;
        public string response;
        public string followUp1;
        public string followUp2;
    }

    // ---------- Google Gemini minimal response DTOs ----------
    [Serializable] private class GeminiPart { public string text; }
    [Serializable] private class GeminiContent { public GeminiPart[] parts; public string role; }
    [Serializable] private class GeminiCandidate { public GeminiContent content; }
    [Serializable] private class GeminiResponse { public GeminiCandidate[] candidates; }

    // Google error envelope
    [Serializable] private class GoogleError { public int code; public string message; public string status; }
    [Serializable] private class GoogleErrorEnvelope { public GoogleError error; }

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
        if (!string.IsNullOrEmpty(flaskExeBuild))
        {
            if (TryLaunchExe(flaskExeBuild))
                return;
        }
        TryLaunchPython(pythonExeEditor, flaskAppPathEditor);
#else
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

            foreach (var proc in Process.GetProcessesByName(exeName))
            {
                try { Debug.Log($"🛑 Killing existing Flask process: {proc.Id}"); proc.Kill(); }
                catch (Exception e) { Debug.LogWarning($"⚠️ Could not kill process {proc.Id}: {e.Message}"); }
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
            flaskProcess.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.Log($"[Flask STDOUT] {e.Data}"); };
            flaskProcess.ErrorDataReceived  += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.LogError($"[Flask STDERR] {e.Data}"); };

            bool started = flaskProcess.Start();
            if (started) { flaskProcess.BeginOutputReadLine(); flaskProcess.BeginErrorReadLine(); Debug.Log($"🚀 Flask EXE launched: {exePath}"); }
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

            Debug.Log($"📂 Launch Flask via Python: {pythonExe} {scriptPath}");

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
            flaskProcess.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.Log($"[Flask STDOUT] {e.Data}"); };
            flaskProcess.ErrorDataReceived  += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.LogError($"[Flask STDERR] {e.Data}"); };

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
                    try { flaskProcess.Kill(); } catch (Exception e) { Debug.LogWarning("⚠️ Could not kill Flask process: " + e.Message); }
                }
            }
            catch (Exception ex) { Debug.LogWarning("⚠️ Error checking Flask process state: " + ex.Message); }
            finally
            {
                try { flaskProcess.Dispose(); } catch { }
                flaskProcess = null;
            }
            Debug.Log("🛑 Flask server stopped.");
        }
    }

    // ===================== Public API =====================
    public void AskLLMWithText(string prompt, Action<string, string, string, string> response)
    {
        if (string.IsNullOrEmpty(geminiApiKey))
            Debug.LogWarning("⚠️ Gemini API key not set! Set it in the Inspector.");

        string jsonPrompt = JsonUtility.ToJson(new PromptData { prompt = prompt, apiKey = geminiApiKey });
        UnityWebRequest request = new UnityWebRequest(apiUrl + "/ask", "POST");
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonPrompt);
        request.uploadHandler = new UploadHandlerRaw(bodyRaw);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.timeout = 25;

        StartCoroutine(SendRequestWithFallback_Text(request, prompt, response));
    }

    public void AskLLMWithAudio(byte[] audioData, Action<string, string, string, string> response)
    {
        if (audioData == null || audioData.Length < 44)
        {
            Debug.LogWarning("No audio data or too short to be valid WAV.");
            response?.Invoke(null, "Error: No or invalid audio data", null, null);
            return;
        }
        if (!LooksLikePcmWav(audioData))
        {
            Debug.LogWarning("Provided audio bytes do not look like a PCM WAV file.");
            response?.Invoke(null, "Error: Audio is not PCM WAV (RIFF/WAVE).", null, null);
            return;
        }

        UnityWebRequest request = new UnityWebRequest(apiUrl + "/audio", "POST");
        request.uploadHandler = new UploadHandlerRaw(audioData);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "audio/wav");
        request.timeout = 60;

        Debug.Log("🎙️ Sent wav audio data to " + apiUrl + "/audio");
        StartCoroutine(SendRequestWithFallback_Audio(request, audioData, response));
    }

    // ===================== Fallback Orchestrators =====================
    private IEnumerator SendRequestWithFallback_Text(UnityWebRequest request, string userPrompt, Action<string, string, string, string> response)
    {
        yield return request.SendWebRequest();
        string result = request.downloadHandler.text;

        if (request.result == UnityWebRequest.Result.ConnectionError || request.result == UnityWebRequest.Result.ProtocolError)
        {
            Debug.LogError($"❌ HTTP Error (Flask): {request.responseCode} - {request.error}");
            Debug.LogError($"❌ Server Response: {result}");
            yield return CallGeminiText(userPrompt, response);
            yield break;
        }

        Debug.Log($"✅ Raw JSON (Flask): {result}");
        ResponseData parsed = null;
        try { parsed = JsonUtility.FromJson<ResponseData>(result); } catch { }
        if (parsed != null && !string.IsNullOrEmpty(parsed.response))
        {
            response?.Invoke(parsed.transcript, parsed.response, parsed.followUp1, parsed.followUp2);
        }
        else
        {
            Debug.LogWarning("❌ Flask returned invalid JSON or empty 'response'. Falling back to Gemini.");
            yield return CallGeminiText(userPrompt, response);
        }
    }

    private IEnumerator SendRequestWithFallback_Audio(UnityWebRequest request, byte[] audioData, Action<string, string, string, string> response)
    {
        yield return request.SendWebRequest();
        string result = request.downloadHandler.text;

        if (request.result == UnityWebRequest.Result.ConnectionError || request.result == UnityWebRequest.Result.ProtocolError)
        {
            Debug.LogError($"❌ HTTP Error (Flask Audio): {request.responseCode} - {request.error}");
            Debug.LogError($"❌ Server Response: {result}");
            yield return CallGeminiAudio(audioData, response);
            yield break;
        }

        Debug.Log($"✅ Raw JSON (Flask Audio): {result}");
        ResponseData parsed = null;
        try { parsed = JsonUtility.FromJson<ResponseData>(result); } catch { }
        if (parsed != null && !string.IsNullOrEmpty(parsed.response))
        {
            response?.Invoke(parsed.transcript, parsed.response, parsed.followUp1, parsed.followUp2);
        }
        else
        {
            Debug.LogWarning("❌ Flask audio returned invalid JSON or empty 'response'. Falling back to Gemini.");
            yield return CallGeminiAudio(audioData, response);
        }
    }

    // ===================== Gemini Fallback (TEXT) with System Instruction =====================
    private IEnumerator CallGeminiText(string userPrompt, Action<string, string, string, string> callback)
    {
        if (string.IsNullOrEmpty(geminiApiKey))
        {
            callback?.Invoke(null, "Error: Missing Gemini API key for fallback.", null, null);
            yield break;
        }

        // JSON-only instruction (matches your Flask)
        string jsonOnlyInstruction =
            "Return ONLY valid JSON with keys: " +
            "transcript (string|null), response (string), followUp1 (string|null), followUp2 (string|null). " +
            "No extra text, no markdown.";

        // Body includes systemInstruction + user content; ask for JSON MIME type
        string body = "{"
            + "\"systemInstruction\":{\"parts\":[{\"text\":" + JsonEscapeToJsonString(systemInstruction) + "}]},"
            + "\"contents\":[{"
            +   "\"role\":\"user\","
            +   "\"parts\":[{"
            +     "\"text\":" + JsonEscapeToJsonString(jsonOnlyInstruction + "\n\nUSER_PROMPT:\n" + userPrompt)
            +   "}]"
            + "}],"
            + "\"generationConfig\":{\"responseMimeType\":\"application/json\"}"
            + "}";

        // Try v1, then v1beta
        yield return StartCoroutine(SendGeminiOnce(body, useV1Beta: false, (ok, textOrErr) =>
        {
            if (ok) HandleGeminiPayloadAsResponse(textOrErr, callback);
            else
            {
                StartCoroutine(SendGeminiOnce(body, useV1Beta: true, (ok2, textOrErr2) =>
                {
                    if (ok2) HandleGeminiPayloadAsResponse(textOrErr2, callback);
                    else     callback?.Invoke(null, "Error: " + textOrErr2, null, null);
                }));
            }
        }));
    }

    // ===================== Gemini Fallback (AUDIO) with System Instruction =====================
    private IEnumerator CallGeminiAudio(byte[] wavBytes, Action<string, string, string, string> callback)
    {
        if (string.IsNullOrEmpty(geminiApiKey))
        {
            callback?.Invoke(null, "Error: Missing Gemini API key for audio fallback.", null, null);
            yield break;
        }

        // v1beta is more reliable for audio
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{geminiModel}:generateContent?key={geminiApiKey}";

        string jsonOnlyInstruction =
            "Return ONLY valid JSON with keys:\n" +
            "  transcript (string|null),\n" +
            "  response (string),\n" +
            "  followUp1 (string|null),\n" +
            "  followUp2 (string|null).";

        string b64 = Convert.ToBase64String(wavBytes);

        string body = "{"
            + "\"systemInstruction\":{\"parts\":[{\"text\":" + JsonEscapeToJsonString(systemInstruction) + "}]},"
            + "\"contents\":[{"
            +   "\"role\":\"user\","
            +   "\"parts\":["
            +       "{\"text\":" + JsonEscapeToJsonString(jsonOnlyInstruction + "\n\nUser task: Analyze the audio for medical education about congenital heart defects.") + "},"
            +       "{"
            +           "\"inline_data\":{"
            +               "\"mime_type\":\"audio/wav\","
            +               "\"data\":\"" + b64 + "\""
            +           "}"
            +       "}"
            +   "]"
            + "}],"
            + "\"generationConfig\":{\"responseMimeType\":\"application/json\"}"
            + "}";

        using (UnityWebRequest req = new UnityWebRequest(url, "POST"))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            req.uploadHandler = new UploadHandlerRaw(bytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 90;

            yield return req.SendWebRequest();

            string raw = req.downloadHandler != null ? req.downloadHandler.text : "(no body)";
            if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.ProtocolError)
            {
                string googleErr = ExtractGoogleErrorMessage(raw);
                string msg = $"Gemini (audio) HTTP {(int)req.responseCode} {req.error}" +
                             (googleErr != null ? $" | {googleErr}" : $" | Body: {raw}");
                Debug.LogError($"❌ {msg}");
                callback?.Invoke(null, "Error: " + msg, null, null);
                yield break;
            }

            string payloadText = ExtractGeminiAllText(raw);
            if (string.IsNullOrEmpty(payloadText))
            {
                string msg = "Gemini (audio) returned no text payload. Body: " + raw;
                Debug.LogWarning("⚠️ " + msg);
                callback?.Invoke(null, msg, null, null);
                yield break;
            }

            ResponseData parsed = null;
            try { parsed = JsonUtility.FromJson<ResponseData>(payloadText); } catch { }

            if (parsed != null && !string.IsNullOrEmpty(parsed.response))
            {
                callback?.Invoke(parsed.transcript, parsed.response, parsed.followUp1, parsed.followUp2);
            }
            else
            {
                callback?.Invoke(null, CleanModelText(payloadText), null, null);
            }
        }
    }

    // ===================== Single Gemini Attempt (v1 or v1beta) =====================
    private IEnumerator SendGeminiOnce(string jsonBody, bool useV1Beta, Action<bool, string> callback)
    {
        string url = BuildGeminiUrl(useV1Beta);

        using (UnityWebRequest req = new UnityWebRequest(url, "POST"))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
            req.uploadHandler = new UploadHandlerRaw(bytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 25;

            yield return req.SendWebRequest();

            string raw = req.downloadHandler != null ? req.downloadHandler.text : "(no body)";
            if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.ProtocolError)
            {
                string googleErr = ExtractGoogleErrorMessage(raw);
                string msg = $"Gemini HTTP {(int)req.responseCode} {req.error}" +
                             (googleErr != null ? $" | {googleErr}" : $" | Body: {raw}");
                Debug.LogError($"❌ {msg}");
                callback?.Invoke(false, msg);
                yield break;
            }

            string payloadText = ExtractGeminiAllText(raw);
            if (string.IsNullOrEmpty(payloadText))
            {
                string msg = "Gemini returned no text payload. Body: " + raw;
                Debug.LogWarning("⚠️ " + msg);
                callback?.Invoke(false, msg);
            }
            else
            {
                callback?.Invoke(true, payloadText);
            }
        }
    }

    // ===================== Helpers =====================
    private string BuildGeminiUrl(bool useV1Beta)
    {
        string version = useV1Beta ? "v1beta" : "v1";
        return $"https://generativelanguage.googleapis.com/{version}/models/{geminiModel}:generateContent?key={geminiApiKey}";
    }

    // Concatenate all parts text for candidate[0]
    private string ExtractGeminiAllText(string geminiJson)
    {
        try
        {
            var resp = JsonUtility.FromJson<GeminiResponse>(geminiJson);
            if (resp?.candidates != null && resp.candidates.Length > 0)
            {
                var cand = resp.candidates[0];
                if (cand?.content?.parts != null && cand.content.parts.Length > 0)
                {
                    var sb = new StringBuilder();
                    foreach (var p in cand.content.parts)
                    {
                        if (!string.IsNullOrEmpty(p?.text))
                        {
                            if (sb.Length > 0) sb.Append("\n");
                            sb.Append(p.text);
                        }
                    }
                    if (sb.Length > 0) return sb.ToString();
                }
            }
        }
        catch { /* fall through to greedy */ }

        return TryGreedyExtractTextFallback(geminiJson);
    }

    private string ExtractGoogleErrorMessage(string json)
    {
        try
        {
            var env = JsonUtility.FromJson<GoogleErrorEnvelope>(json);
            if (env?.error != null && !string.IsNullOrEmpty(env.error.message))
                return $"{env.error.status} ({env.error.code}): {env.error.message}";
        }
        catch { }
        return null;
    }

    private void HandleGeminiPayloadAsResponse(string textPayload, Action<string, string, string, string> callback)
    {
        ResponseData parsed = null;
        try { parsed = JsonUtility.FromJson<ResponseData>(textPayload); } catch { }

        if (parsed != null && !string.IsNullOrEmpty(parsed.response))
        {
            callback?.Invoke(parsed.transcript, parsed.response, parsed.followUp1, parsed.followUp2);
        }
        else
        {
            callback?.Invoke(null, CleanModelText(textPayload), null, null);
        }
    }

    private string TryGreedyExtractTextFallback(string json)
    {
        int idx = json.IndexOf("\"text\":", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;

        int start = json.IndexOf('"', idx + 7);
        if (start < 0) return null;
        int end = start + 1;
        var sb = new StringBuilder();
        bool escape = false;

        for (; end < json.Length; end++)
        {
            char c = json[end];
            if (escape) { sb.Append(c); escape = false; }
            else
            {
                if (c == '\\') { sb.Append(c); escape = true; }
                else if (c == '"') break;
                else sb.Append(c);
            }
        }

        string raw = sb.ToString();
        raw = raw.Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\"", "\"").Replace("\\\\", "\\");
        return raw;
    }

    private string CleanModelText(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        if (s.StartsWith("```")) s = s.Trim('`', '\n', '\r', ' ');
        return s.Trim();
    }

    private string JsonEscapeToJsonString(string s)
    {
        if (s == null) return "null";
        s = s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
        return "\"" + s + "\"";
    }

    // Minimal WAV/PCM sanity check (RIFF + WAVE + fmt + data)
    private bool LooksLikePcmWav(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 44) return false;
            if (!(bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46)) return false; // RIFF
            if (!(bytes[8] == 0x57 && bytes[9] == 0x41 && bytes[10] == 0x56 && bytes[11] == 0x45)) return false; // WAVE
            if (!(bytes[12] == 0x66 && bytes[13] == 0x6D && bytes[14] == 0x74 && bytes[15] == 0x20)) return false; // fmt
            ushort audioFormat = BitConverter.ToUInt16(bytes, 20); // 1=PCM, 3=float
            if (audioFormat != 1 && audioFormat != 3) return false;
            for (int i = 36; i < bytes.Length - 4; i++)
                if (bytes[i] == 0x64 && bytes[i + 1] == 0x61 && bytes[i + 2] == 0x74 && bytes[i + 3] == 0x61) return true; // data
            return false;
        }
        catch { return false; }
    }
}
