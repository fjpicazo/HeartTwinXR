import os
import numpy as np
import nibabel as nib
import trimesh
from trimesh import repair
from skimage import measure
from scipy.ndimage import gaussian_filter
from totalsegmentator.python_api import totalsegmentator
from totalsegmentator.map_to_binary import class_map
import xatlas

# optional smoothing
try:
    from trimesh.smoothing import filter_taubin
    TAUBIN_OK = True
except Exception:
    TAUBIN_OK = False

# ===============================
# Config (speed vs quality)
# ===============================
SMOOTH_SIGMA      = 1.0
MARCHING_STEP     = 2
TAUBIN_ITERS      = 6

# ===============================
# TotalSegmentator
# ===============================
def run_totalsegmentator(ct_path, task="heartchambers_highres", fast=False):
    print(f"🟢 Running TotalSegmentator task: {task}")
    seg_img = totalsegmentator(ct_path, output=None, task=task, fast=fast)
    print(f"✅ Segmentation done ({task})")
    return seg_img.get_fdata(), seg_img.affine

# ===============================
# Mesh utilities
# ===============================
def clean_and_orient(mesh: trimesh.Trimesh) -> trimesh.Trimesh:
    mesh.remove_degenerate_faces()
    mesh.remove_duplicate_faces()
    mesh.remove_unreferenced_vertices()
    repair.fix_normals(mesh)
    try:
        if mesh.volume < 0:
            mesh.invert()
    except Exception:
        pass
    return mesh

# ===============================
# UV unwrap (xatlas) — unwrap pre-affine
# ===============================
def unwrap_with_xatlas(mesh: trimesh.Trimesh):
    vmapping, new_indices, uvs = xatlas.parametrize(mesh.vertices, mesh.faces)
    mesh2 = trimesh.Trimesh(vertices=mesh.vertices[vmapping], faces=new_indices, process=False)
    repair.fix_normals(mesh2)
    uv_min, uv_max = uvs.min(0), uvs.max(0)
    uvs = (uvs - uv_min) / np.maximum(uv_max - uv_min, 1e-8)
    return mesh2, uvs

# ===============================
# Export OBJ (geometry + UVs only; no textures/MTL)
# ===============================
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine):
    if affine is not None:
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
        try:
            if np.linalg.det(affine[:3, :3]) < 0:
                mesh.faces = mesh.faces[:, [0, 2, 1]]
        except Exception:
            pass

    mesh = clean_and_orient(mesh)

    with open(output_path, "w") as f:
        for v in mesh.vertices:
            f.write(f"v {v[0]} {v[1]} {v[2]}\n")
        for uv in uvs:
            f.write(f"vt {uv[0]} {uv[1]}\n")
        for face in (mesh.faces + 1):
            f.write(f"f {face[0]}/{face[0]} {face[1]}/{face[1]} {face[2]}/{face[2]}\n")

    print(f"💾 Saved OBJ (UVs only): {output_path}")

# ===============================
# Main — task selection
#   - "heart"  -> only heartchambers_highres
#   - "total"  -> ONLY total, include EVERYTHING (no filtering, no skips)
#   - other    -> comma-separated list of tasks
# ===============================
def main(ct_path, output_dir, segmentation_task="heart"):
    os.makedirs(output_dir, exist_ok=True)

    print("🧹 Clearing old OBJ files...")
    for f in os.listdir(output_dir):
        if f.lower().endswith(".obj"):
            try:
                os.remove(os.path.join(output_dir, f))
            except Exception as e:
                print(f"⚠️ Could not delete {f}: {e}")

    task_str = str(segmentation_task).strip().lower()
    if task_str == "heart":
        tasks_to_run = ["heartchambers_highres"]
    elif task_str == "total":
        tasks_to_run = ["total"]  # do EVERYTHING from the 'total' task
    else:
        tasks_to_run = [t.strip() for t in str(segmentation_task).split(",") if t.strip()]

    processed_names = set()
    affine_for_save = None

    for task in tasks_to_run:
        seg_data, affine_for_save = run_totalsegmentator(ct_path, task=task, fast=False)
        cmap = class_map.get(task, {})
        print(f"🧩 Using {len(cmap)} labels for task '{task}'")

        spacing = np.abs(np.diag(affine_for_save))[:3]

        for label_id in np.unique(seg_data):
            if int(label_id) == 0:
                continue

            # Resolve label name robustly
            label_name = None
            if isinstance(cmap, dict):
                if int(label_id) in cmap:
                    label_name = cmap[int(label_id)]
                else:
                    for k, v in cmap.items():
                        if v == int(label_id):
                            label_name = k
                            break
            if not label_name:
                label_name = f"{task}_label_{int(label_id)}"

            lname = (label_name or "").lower()

            # 🚫 No filtering or skipping when task == "total"
            # (keeps EVERYTHING, including "heart")

            # De-dupe across tasks by name (still sensible)
            if lname in processed_names:
                continue

            print(f"🔹 Meshing {task}: {label_name}")
            mask = (seg_data == int(label_id))
            if not mask.any():
                continue

            try:
                smoothed = gaussian_filter(mask.astype(np.float32), sigma=SMOOTH_SIGMA)
                verts, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5, spacing=spacing,
                    step_size=MARCHING_STEP, allow_degenerate=False
                )
                mesh = trimesh.Trimesh(vertices=verts, faces=faces, process=False)

                if TAUBIN_OK and TAUBIN_ITERS > 0:
                    try:
                        filter_taubin(mesh, lamb=0.5, nu=-0.53, iterations=int(TAUBIN_ITERS))
                    except Exception as e:
                        print(f"⚠️ Taubin smoothing skipped: {e}")

                mesh_uv, uvs = unwrap_with_xatlas(mesh)

                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                save_obj_with_uvs_only(mesh_uv, uvs, out_obj, affine=affine_for_save)

                processed_names.add(lname)

            except Exception as e:
                print(f"❌ Failed to mesh {label_name}: {e}")

    print("✅ All segmentations processed, OBJ (UVs only) saved.")
    return True

if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes_uv_only"
    # "heart" -> only heartchambers_highres
    # "total" -> EVERYTHING from 'total'
    main(ct_path, output_dir, segmentation_task="total")
