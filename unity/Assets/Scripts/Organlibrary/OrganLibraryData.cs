using UnityEngine;
using System.Collections.Generic;

[CreateAssetMenu(fileName = "OrganLibrary", menuName = "Organ Library/Organ Library")]
public class OrganLibraryData : ScriptableObject
{
    public List<OrganGroupData> organs;
}
