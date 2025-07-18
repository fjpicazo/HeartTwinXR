using UnityEngine;
using TMPro;

public class LLMUIController : MonoBehaviour
{
    public TMP_Text inputField;
    public TMP_Text responseText;

    public void OnAskButtonClicked()
    {
        string prompt = inputField.text;

        LLMManager.Instance.AskLLM(prompt, (response) =>
        {
            if (response != null)
                responseText.text = response;
            else
                responseText.text = "⚠️ Failed to get a response.";
        });
    }
}