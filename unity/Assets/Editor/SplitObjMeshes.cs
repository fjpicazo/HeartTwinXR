using UnityEngine;
using UnityEditor;
using System.IO;
using System.Linq;

public class SplitObjMeshes : MonoBehaviour
{
    [MenuItem("Tools/Split Selected OBJ Children")]
    static void SplitSelectedObj()
    {
        var selected = Selection.activeGameObject;
        if (selected == null)
        {
            Debug.LogWarning("Select a combined OBJ prefab or instance first!");
            return;
        }

        string folder = EditorUtility.SaveFolderPanel("Select Output Folder", "", "");
        if (string.IsNullOrEmpty(folder)) return;

        MeshFilter[] meshFilters = selected.GetComponentsInChildren<MeshFilter>();
        Debug.Log($"Found {meshFilters.Length} meshes under {selected.name}");

        foreach (var mf in meshFilters)
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;

            string safeName = mf.name.Replace(" ", "_");
            string path = Path.Combine(folder, $"{safeName}.obj");
            ExportMeshToObj(mesh, path);
            Debug.Log($"💾 Exported {path}");
        }
    }

    static void ExportMeshToObj(Mesh mesh, string path)
    {
        using (StreamWriter sw = new StreamWriter(path))
        {
            sw.WriteLine($"o {mesh.name}");

            foreach (var v in mesh.vertices)
                sw.WriteLine($"v {v.x} {v.y} {v.z}");

            foreach (var n in mesh.normals)
                sw.WriteLine($"vn {n.x} {n.y} {n.z}");

            foreach (var uv in mesh.uv)
                sw.WriteLine($"vt {uv.x} {uv.y}");

            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                int[] tris = mesh.GetTriangles(i);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    // OBJ uses 1-based indexing
                    sw.WriteLine($"f {tris[t]+1}/{tris[t]+1}/{tris[t]+1} {tris[t+1]+1}/{tris[t+1]+1}/{tris[t+1]+1} {tris[t+2]+1}/{tris[t+2]+1}/{tris[t+2]+1}");
                }
            }
        }
    }
}
