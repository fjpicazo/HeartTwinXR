using UnityEngine;

[CreateAssetMenu(fileName = "NewOrganPart", menuName = "Organ Library/OrganPart")]
public class OrganPartData : ScriptableObject
{
    public string organPartName;
    public GameObject organPartPrefab;
    public string description;
    public string filePath; // Path to the .obj file (for runtime loading) 
}