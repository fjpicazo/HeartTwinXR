using UnityEngine;

public class LLMClickable : MonoBehaviour
{
    public void OnClicked()
    {
        Debug.Log($"🧠 OnClicked triggered on {gameObject.name}");

        string objectName = gameObject.name;
        string initialQuestion = $"What is the {objectName}?";

        string[] followUps = new string[]
        {
            $"What does the {objectName} do?",
            $"How does the {objectName} interact with other organs?"
        };

        LLMBoardManager.Instance.ShowBoard(initialQuestion, followUps);
    }
}