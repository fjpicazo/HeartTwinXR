using UnityEngine;
using UnityEngine.UI;
using TMPro;
public class LLMBoardUI : MonoBehaviour
{
    public TextMeshProUGUI questionText;
    public TextMeshProUGUI answerText;
    public RectTransform viewportContent; // Reference to the content window so that it can be resized based on the answer length
    public Button[] followUpButtons;
    public Button startRecordingButton;
    public Button stopRecordingButton;


    public void SetContent(string question, string[] followUps)
    {
        questionText.text = question;
        answerText.text = " Loading...";

        for (int i = 0; i < followUpButtons.Length; i++)
        {
            if (i < followUps.Length)
            {
                followUpButtons[i].gameObject.SetActive(true);
                followUpButtons[i].GetComponentInChildren<TextMeshProUGUI>().text = followUps[i];
                int index = i; // Capture the current index for the button click event
                followUpButtons[i].onClick.AddListener(() => LLMBoardManager.Instance.AskFollowUp(followUps[index]));
            }
            else
            {
                followUpButtons[i].gameObject.SetActive(false);
            }
        }
        // Call the LLMManager to get the answer
        LLMManager.Instance.AskLLMWithText(question, SetBoardFields);
    }

    public void SetBoardFields(string question, string answer)
    {
        if (questionText != null)
            questionText.text = question;
        if (answerText != null)
            answerText.text = answer;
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
}