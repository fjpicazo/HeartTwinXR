using UnityEditor.Compilation;
using UnityEngine;
using TMPro;

public class LLMBoardManager : MonoBehaviour
{
    public static LLMBoardManager Instance;

    [Header("LLM Board Setup")]
    public GameObject boardPrefab; // Assign your board prefab in Inspector
    public float distanceFromCamera = 1.5f;
    private GameObject currentBoard;

    void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    public void ShowBoard(string question)
    {
        if (currentBoard == null)
        {
            // First time: spawn the board
            Vector3 spawnPos = Camera.main.transform.position + Camera.main.transform.forward * distanceFromCamera;
            Quaternion spawnRot = Quaternion.LookRotation(Camera.main.transform.forward);

            currentBoard = Instantiate(boardPrefab, spawnPos, spawnRot);
        }
        else
        {
            // Just reactivate and move it in front of the camera
            currentBoard.SetActive(true);
            currentBoard.transform.position = Camera.main.transform.position + Camera.main.transform.forward * distanceFromCamera;
            currentBoard.transform.rotation = Quaternion.LookRotation(Camera.main.transform.forward);
        }

        // Update contents
        currentBoard.GetComponent<LLMBoardUI>().SetContent(question);
    }


    public void CloseBoard()
    {
        if (currentBoard != null)
            currentBoard.SetActive(false); // Hide instead of destroying
    }

    public void StartVoiceInput()
    {
        AudioRecordingManager.Instance.startRecording();
    }

    public void EndVoiceInput()
    {
        byte[] audioData = AudioRecordingManager.Instance.StopRecording();
        if (audioData != null)
        {
            //Create new Q&A panel for this interaction 
            GameObject QaPanel = currentBoard.GetComponent<LLMBoardUI>().addQaPanel();
            TextMeshProUGUI questionText = QaPanel.transform.Find("LLMQuestion").GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI answerText = QaPanel.transform.Find("LLMResponse").GetComponent<TextMeshProUGUI>();

            // Send audio data to LLM and update previously created panel when response comes back 
            LLMManager.Instance.AskLLMWithAudio(audioData, (string question, string response, string followUp1, string followUp2) =>
            {
                currentBoard.GetComponent<LLMBoardUI>().SetBoardFields(question, response, followUp1, followUp2, questionText, answerText);
            });
        }
        else
        {
            Debug.Log("No audio data recorded.");
        }
    }

   
}
    