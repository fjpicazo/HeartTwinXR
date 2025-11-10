using UnityEngine;

[CreateAssetMenu(fileName = "NewOrganPart", menuName = "Organ Library/OrganPart")]
public class OrganPartData : ScriptableObject
{
    public string organPartName;
    public string filePath; //Full Path to the .obj file (for runtime loading) Or relative path in Resources for preloaded models 
}