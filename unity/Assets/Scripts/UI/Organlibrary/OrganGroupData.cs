using UnityEngine;
using System.Collections.Generic;

[CreateAssetMenu(fileName = "NewOrganGroup", menuName = "Organ Library/OrganGroup")]
public class OrganGroupData : ScriptableObject
{
    public string organName;

    // List of OrganPartData references
    public List<OrganPartData> parts;

    [Tooltip("If true, this group uses .obj files (loaded at runtime). If false, uses prefabs from Resources folder.")]
    // Flag to indicate if this organ group uses .obj files or prefabs
    // Runtime organ groups automatically set this to true
    // For premade library groups, toggle this to true if you want to use .obj files instead of prefabs
    public bool usesObjFiles = false;

    [HideInInspector]
    // Flag to indicate if this is an organ group created at runtime and not a prefab instance
    // defaults to false for organ groups created in the editor
    public bool isCreatedAtRuntime = false;

    [Tooltip("Asset folder path (e.g., 'Assets/Resources/Prefabs/OrganGroup'). All prefabs in this folder will be automatically added as organ parts.")]
    // Base folder path where all parts in this group are located.
    // Used for finding materials, classifiers, and CT volumes in the same folder.
    // Enter an asset folder path and parts will be auto-generated from prefabs in that folder.
    public string folderPath;
}