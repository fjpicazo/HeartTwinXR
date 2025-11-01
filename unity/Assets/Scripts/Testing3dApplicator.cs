using System.Collections.Generic;
using UnityEngine;

public class Testing3dApplicator : MonoBehaviour
{
    public CT3DMaterialApplicator applicator;
    public List<GameObject> testObject;
    public Material testMaterial;
    public string folderPath;
    void Awake()
    {
        GameObject go = new GameObject("CT_3D_Applicator");
        applicator = go.AddComponent<CT3DMaterialApplicator>();
    }
    void Start()
    {
        applicator.Initialize(testMaterial, folderPath);
        foreach (var obj in testObject)
        {
            applicator.ApplyToObject(obj);
        }
    }

  
}
