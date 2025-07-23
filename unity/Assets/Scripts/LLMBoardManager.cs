using UnityEngine;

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

    public void ShowBoard(string question, HeartBuddyResponse response)
    {
        if (currentBoard != null)
            Destroy(currentBoard);

        // Spawn in front of the camera
        Vector3 spawnPos = Camera.main.transform.position + Camera.main.transform.forward * distanceFromCamera;
        Quaternion spawnRot = Quaternion.LookRotation(Camera.main.transform.forward);

        currentBoard = Instantiate(boardPrefab, spawnPos, spawnRot);
        currentBoard.GetComponent<LLMBoardUI>().SetContent(question, followUps);



    }

    /// Optional: called when clicking follow-up button
    public void AskFollowUp(string question)
    {
        // You can replace this with actual backend call
        Debug.Log("Follow-up clicked: " + question);
        // Fake test response
        ShowBoard(question, new string[] {
            "Another question?", "And another?"
        });
    }

    public void CloseBoard()
    {
        if (currentBoard != null)
        {
            Destroy(currentBoard);
            currentBoard = null;
        }
    }
}
    