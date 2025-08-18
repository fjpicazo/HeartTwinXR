using UnityEngine;
using UnityEngine.Networking;
using System;
using System.Collections;

public class LLMManager : MonoBehaviour
{

    public static LLMManager Instance; //makes it so the manager can be called globally with LLMManager.instance
    [SerializeField] private string apiUrl = "http://localhost:5000/ask";

    [Serializable]
    private class PromptData
    {
        public string prompt;
    }

    [Serializable]
    public class ResponseData
    {
        public string response;
    }


    void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject); // ensure only one instance of this exists at runtime
    }

    public void AskLLM(string prompt, Action<string> response)
    {
        string jsonPrompt = JsonUtility.ToJson(new PromptData { prompt = prompt });
        UnityWebRequest request = new UnityWebRequest(apiUrl, "POST");
        byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPrompt);
        request.uploadHandler = new UploadHandlerRaw(bodyRaw);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");

        StartCoroutine(SendRequest(request, response));
    }

    private IEnumerator SendRequest(UnityWebRequest request, Action<string> response)
    {
        yield return request.SendWebRequest();

        string result = request.downloadHandler.text;

        if (request.result == UnityWebRequest.Result.ConnectionError || request.result == UnityWebRequest.Result.ProtocolError)
        {
            Debug.LogError($"❌ HTTP Error: {request.responseCode} - {request.error}");
            Debug.LogError($"❌ Server Response: {result}");
            response?.Invoke("Error: " + result);
        }
        else
        {
            Debug.Log($"✅ Raw JSON: {result}");

            // Deserialize and extract "response" field
            ResponseData parsed = JsonUtility.FromJson<ResponseData>(result);
            if (parsed != null && !string.IsNullOrEmpty(parsed.response))
                response?.Invoke(parsed.response);
            else
                response?.Invoke("⚠️ Failed to parse response");
        }
    }


}
