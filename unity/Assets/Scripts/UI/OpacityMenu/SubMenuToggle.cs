using UnityEngine;
using UnityEngine.UI;

public class SubMenuToggle : MonoBehaviour
{
    public GameObject subMenu; // Assign the SubMenu GameObject here

    private bool isOpen = false;

    void Start()
    {
        Button btn = GetComponent<Button>();
        if (btn != null)
        {
            btn.onClick.AddListener(ToggleSubMenu);
        }
    }

    void ToggleSubMenu()
    {
        if (subMenu != null)
        {
            isOpen = !isOpen;
            subMenu.SetActive(isOpen);
        }
    }
}