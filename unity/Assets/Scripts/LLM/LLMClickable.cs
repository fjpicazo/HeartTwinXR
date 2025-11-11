using UnityEngine;

public class LLMClickable : MonoBehaviour
{
    public void OnClicked()
    {
        Debug.Log($"🧠 OnClicked triggered on {gameObject.name}");

        string objectName = gameObject.name;
        string initialQuestion = $"What is the function of the {objectName}?";

        LLMBoardManager.Instance.ShowBoard(initialQuestion);
    }
}