using UnityEngine;
using UnityEngine.Networking;
using System.Collections;

public class HeartBuddyAPI : MonoBehaviour
{
    public string flaskURL = "http://localhost:5000/ask";  // later we will change the host name.

    public IEnumerator AskHeartBuddy(string userPrompt)
    {
        // Create JSON payload
        string jsonPayload = "{\"prompt\": \"" + userPrompt.Replace("\"", "\\\"") + "\"}";

        // Send POST request
        UnityWebRequest request = new UnityWebRequest(flaskURL, "POST");
        byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonPayload);
        request.uploadHandler = new UploadHandlerRaw(bodyRaw);
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");

        yield return request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
        {
            Debug.LogError("Error: " + request.error);
        }
        else
        {
            string json = request.downloadHandler.text;
            Debug.Log("Raw JSON: " + json);

            HeartBuddyResponse result = JsonUtility.FromJson<HeartBuddyResponse>(json);
            DisplayResponse(result);
        }
    }

    void DisplayResponse(HeartBuddyResponse data)
    {
        Debug.Log("Summary: " + data.summary);
        Debug.Log("Risks: " + string.Join(", ", data.risks));
        Debug.Log("Related Regions: " + string.Join(", ", data.related_regions));
        Debug.Log("Recommendations: " + data.recommendations);

        // TODO: Brayden we will need to update Unity UI or trigger highlighting here
    }
}

public class HeartBuddyResponse
{
    public string summary;
    public string[] risks;
    public string[] related_regions;
    public string recommendations;
}

