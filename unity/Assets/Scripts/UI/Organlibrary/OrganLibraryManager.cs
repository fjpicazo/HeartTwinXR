using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using TMPro;

public class OrganLibraryManager : MonoBehaviour
{
    [Header("Library Data")]
    public OrganLibraryData organLibrary;

    [Header("UI")]
    public GameObject organButtonPrefab;      // prefab with Image + Text + Button
    public Transform buttonContainer;         // UI parent for buttons (e.g., VerticalLayoutGroup)

    [Header("Spawning")]
    public Transform spawnParent;             // where organ parts will be instantiated
    public Vector3 spawnOffset = Vector3.zero;

    void Start()
    {
        PopulateUI();
    }

    void PopulateUI()
    {
        foreach (OrganGroupData organ in organLibrary.organs)
        {
            GameObject buttonGO = Instantiate(organButtonPrefab, buttonContainer);


            // Set icon and label
            Image icon = buttonGO.GetComponentInChildren<Image>();
            TextMeshProUGUI label = buttonGO.GetComponentInChildren<TextMeshProUGUI>();

            if (icon != null) icon.sprite = organ.icon;
            if (label != null) label.text = organ.organName;

            // Hook up click action
            Button button = buttonGO.GetComponent<Button>();
            button.onClick.AddListener(() => SpawnOrgan(organ));
        }
    }

    void SpawnOrgan(OrganGroupData organ)
    {
        Debug.Log($"Spawning organ: {organ.organName}");

        foreach (OrganPartData part in organ.parts)
        {
            if (part.organPartPrefab != null)
            {
                GameObject instance = Instantiate(
                    part.organPartPrefab,
                    spawnParent.position + spawnOffset,
                    Quaternion.identity,
                    spawnParent
                );

                instance.name = part.organPartName;

                // Ensures the OrganDataReference script is attached and filled
                OrganDataReference reference = instance.GetComponent<OrganDataReference>();
                if (reference == null)
                {
                    reference = instance.AddComponent<OrganDataReference>();
                }

                reference.partData = part;
                reference.groupData = organ;
        }
            else
            {
                Debug.LogWarning($"Missing prefab for organ part: {part.organPartName}");
            }
        }
    }
}