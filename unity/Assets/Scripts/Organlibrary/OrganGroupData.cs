using UnityEngine;
using System.Collections.Generic;

[CreateAssetMenu(fileName = "NewOrganGroup", menuName = "Organ Library/OrganGroup")]
public class OrganGroupData : ScriptableObject
{
    public string organName;
    public Sprite icon;
    public string description;

    // List of OrganPartData references
    public List<OrganPartData> parts;
}