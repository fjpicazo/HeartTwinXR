using UnityEngine;
using UnityEngine.UI;
using TMPro; 
public class LLMBoardUI : MonoBehaviour
{
    public TextMeshProUGUI questionText;
    public TextMeshProUGUI answerText;
    public RectTransform viewportContent; // Reference to the content window so that it can be resized based on the answer length
    public Button[] followUpButtons;
    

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
        LLMManager.Instance.AskLLM(question, SetAnswer);
    }

    private void SetAnswer(string answer)
    {
        answerText.text = answer;
    }

  
}