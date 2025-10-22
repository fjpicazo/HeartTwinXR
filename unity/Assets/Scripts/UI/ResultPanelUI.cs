using UnityEngine;
using TMPro;

public class ResultPanelUI : MonoBehaviour
{
    [Header("TMP References")]
    public TextMeshProUGUI folderNameTMP;
    public TextMeshProUGUI resultTMP;

    /// <summary>
    /// Quick setter used by ResultsManager.
    /// </summary>
    public void Set(string folderName, string resultText)
    {
        if (folderNameTMP) folderNameTMP.text = folderName;
        if (resultTMP)     resultTMP.text     = resultText;
    }
}
