using UnityEngine;

public class LLMBoardCloser : MonoBehaviour
{
    public void CloseBoard()
    {
        if (LLMBoardManager.Instance != null)
        {
            LLMBoardManager.Instance.CloseBoard();
        }
    }
}