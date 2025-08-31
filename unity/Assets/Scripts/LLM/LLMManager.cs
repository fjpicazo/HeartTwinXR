using UnityEngine;
using UnityEngine.Networking;
using System;
using System.Collections;


public class LLMManager : MonoBehaviour
{

    public static LLMManager Instance; //makes it so the manager can be called globally with LLMManager.instance
    [SerializeField] private string apiUrl = "http://localhost:5000";

    [Serializable]
    private class PromptData
    {
        public string prompt;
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
            Instance = this;
        else
            Destroy(gameObject); // ensure only one instance of this exists at runtime
    }

    public void AskLLMWithText(string prompt, Action<string, string, string, string> response)
    {
        string jsonPrompt = JsonUtility.ToJson(new PromptData { prompt = prompt });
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

        Debug.Log("sent wav audio data to " + apiUrl + "/audio");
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

            // Deserialize and extract "response" field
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
