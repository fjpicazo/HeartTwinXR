using UnityEngine;
using UnityEngine.UI;
using TMPro;
public class LLMBoardUI : MonoBehaviour
{
    public GameObject QaPanelPrefab;
    public RectTransform viewportContent; // Reference to the content window so that it can be resized based on the answer length
    public ScrollRect scrollRect; // Reference to the scroll rect so that it can be scrolled to bottom when a new panel is added
    public Button[] followUpButtons;
    public Button startRecordingButton;
    public Button stopRecordingButton;


    public void SetContent(string question)
    {
        //disable the follow up buttons while loading the new content
        followUpButtons[0].interactable = false;
        followUpButtons[0].onClick.RemoveAllListeners();
        followUpButtons[0].GetComponentInChildren<TextMeshProUGUI>().text = "Loading..";
 

        followUpButtons[1].interactable = false;
        followUpButtons[1].onClick.RemoveAllListeners();
        followUpButtons[1].GetComponentInChildren<TextMeshProUGUI>().text = "Loading..";



        // Add a new Q&A panel for the main question
        GameObject panelInstance = addQaPanel(question);
        TextMeshProUGUI questionText = panelInstance.transform.Find("LLMQuestion").GetComponent<TextMeshProUGUI>();
        TextMeshProUGUI answerText = panelInstance.transform.Find("LLMResponse").GetComponent<TextMeshProUGUI>();


        // Call the LLMManager to get the answer and update the panel when the response is received
        LLMManager.Instance.AskLLMWithText(question, (string q, string r, string followUp1, string followUp2) =>
        {
            SetBoardFields(q, r, followUp1, followUp2, questionText, answerText);
        });
    }

    public void SetBoardFields(string question, string answer, string followUp1, string followUp2, TextMeshProUGUI questionText, TextMeshProUGUI answerText)
    {
        Debug.LogError(question);
        if (questionText != null && !string.IsNullOrEmpty(question))
        {
            questionText.text = question;
        }
        if (answerText != null && !string.IsNullOrEmpty(answer))
        {
            answerText.text = answer;
        }
        // Set up follow-up buttons if follow-up questions are provided
        if (!string.IsNullOrEmpty(followUp1))
        {
            followUpButtons[0].interactable = true;
            followUpButtons[0].GetComponentInChildren<TextMeshProUGUI>().text = followUp1;
            followUpButtons[0].onClick.RemoveAllListeners();
            followUpButtons[0].onClick.AddListener(() => SetContent(followUp1));
        }
        if (!string.IsNullOrEmpty(followUp2))
        {
            followUpButtons[1].interactable = true;
            followUpButtons[1].GetComponentInChildren<TextMeshProUGUI>().text = followUp2;
            followUpButtons[1].onClick.RemoveAllListeners();
            followUpButtons[1].onClick.AddListener(() => SetContent(followUp2));
        }




    }

    public void StartVoiceInput()
    {
        startRecordingButton.gameObject.SetActive(false);
        stopRecordingButton.gameObject.SetActive(true);
        LLMBoardManager.Instance.StartVoiceInput();
    }

    public void EndVoiceInput()
    {
        startRecordingButton.gameObject.SetActive(true);
        stopRecordingButton.gameObject.SetActive(false);
        LLMBoardManager.Instance.EndVoiceInput();
    }

    //adds a Qa panel to the board and returns a reference to it so that it can be updated later
    //makes the question text "question" and the answer text "Loading..." by default
    public GameObject addQaPanel(string question = "")
    {
        // Spawn a new Qa panel under viewportContent
        GameObject panelInstance = Instantiate(QaPanelPrefab, viewportContent);
        // Get references to the text components in the instantiated panel
        TextMeshProUGUI questionText = panelInstance.transform.Find("LLMQuestion").GetComponent<TextMeshProUGUI>();
        TextMeshProUGUI answerText = panelInstance.transform.Find("LLMResponse").GetComponent<TextMeshProUGUI>();
        questionText.text = question;
        answerText.text = "Loading...";


        LayoutRebuilder.ForceRebuildLayoutImmediate(viewportContent);
        Canvas.ForceUpdateCanvases();
        // Get the height of the new panel amd viewport to adjust padding
        float panelHeight = panelInstance.GetComponent<RectTransform>().rect.height;
        float viewportHeight = scrollRect.viewport.rect.height;

        VerticalLayoutGroup layout = viewportContent.GetComponent<VerticalLayoutGroup>();
        layout.padding.bottom = Mathf.FloorToInt(viewportHeight - panelHeight); 

        scrollRect.verticalNormalizedPosition = 0f; // Scroll to bottom to show the new panel
      
        return panelInstance;
    }
}