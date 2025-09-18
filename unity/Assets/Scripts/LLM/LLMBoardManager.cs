using UnityEngine;
using TMPro;

public class LLMBoardManager : MonoBehaviour
{
    public static LLMBoardManager Instance;

    [Header("LLM Board Setup")]
    public GameObject currentBoard; // Assign your LLM board
    public GameObject currentBoardRoot; //  Assign your LLM grab part
    public float distanceFromCamera = 2.0f;
    public string defaultQuestion1 = "What is the use of this program?";
    public string defaultQuestion2 = "What is a congenital heart defect?";

    void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    void Start()
    {
        currentBoard.GetComponent<LLMBoardUI>().SetFollowUpQuestions(defaultQuestion1, defaultQuestion2);
    }

    public void ShowBoard(string question)
    {
        if (currentBoard == null)
        {
            Debug.LogError("No board assigned in the scene!");
            return;
        }
        else
        {
            // Just reactivate and move it in front of the camera
            currentBoardRoot.SetActive(true);
            currentBoardRoot.transform.position = Camera.main.transform.position + Camera.main.transform.forward * distanceFromCamera;
            currentBoardRoot.transform.rotation = Quaternion.LookRotation(Camera.main.transform.forward);
        }

        // Update contents
        currentBoard.GetComponent<LLMBoardUI>().SetContent(question);
    }


    public void CloseBoard()
    {
        if (currentBoardRoot != null)
            currentBoardRoot.SetActive(false); // Hide instead of destroying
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
    