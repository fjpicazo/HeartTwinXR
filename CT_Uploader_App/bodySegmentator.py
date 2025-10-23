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
SMOOTH_SIGMA      = 1.0      # mask blur before meshing (geometry smoothness)
MARCHING_STEP     = 2        # marching-cubes sampling (1=sharper, slower)
TAUBIN_ITERS      = 6        # light non-shrinking smoothing; 0 disables

# Only pull these from the 'total' task (to avoid duplicating what heartchambers_highres already gives)
TOTAL_ALLOW_SUBSTRINGS = ("vein", "vena", "cava")  # e.g., vena_cava_inferior/superior, pulmonary_vein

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
# UV unwrap (xatlas) — same as your liked version
# ===============================
def unwrap_with_xatlas(mesh: trimesh.Trimesh):
    vmapping, new_indices, uvs = xatlas.parametrize(mesh.vertices, mesh.faces)
    mesh2 = trimesh.Trimesh(vertices=mesh.vertices[vmapping], faces=new_indices, process=False)
    repair.fix_normals(mesh2)
    # normalize to [0,1]
    uv_min, uv_max = uvs.min(0), uvs.max(0)
    uvs = (uvs - uv_min) / np.maximum(uv_max - uv_min, 1e-8)
    return mesh2, uvs

# ===============================
# Export OBJ (geometry + UVs only; no textures/MTL)
# ===============================
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine):
    # apply affine once (for geometry coordinates)
    if affine is not None:
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
        try:
            if np.linalg.det(affine[:3, :3]) < 0:
                mesh.faces = mesh.faces[:, [0, 2, 1]]
        except Exception:
            pass

    mesh = clean_and_orient(mesh)

    # Write a minimal OBJ: v, vt, f (no mtl, no map_Kd)
    with open(output_path, "w") as f:
        for v in mesh.vertices:
            f.write(f"v {v[0]} {v[1]} {v[2]}\n")
        # keep vt as-is (you handle v-flip only during baking in your other script)
        for uv in uvs:
            f.write(f"vt {uv[0]} {uv[1]}\n")
        # faces (1-based indices) referencing matching v/vt indices
        for face in (mesh.faces + 1):
            f.write(f"f {face[0]}/{face[0]} {face[1]}/{face[1]} {face[2]}/{face[2]}\n")

    print(f"💾 Saved OBJ (UVs only): {output_path}")

# ===============================
# Main
# ===============================
def main(ct_path, output_dir, seg_mode="heartchambers_highres"):
    os.makedirs(output_dir, exist_ok=True)

    # clean old models
    for f in os.listdir(output_dir):
        if f.lower().endswith(".obj"):
            try:
                os.remove(os.path.join(output_dir, f))
            except:
                pass

    print("📥 Loading CT scan (for spacing only)...")
    ct_img = nib.load(ct_path)  # used to get spacing via affine from TS later
    processed_names = set()  # to avoid duplicates across tasks
    tasks_to_run = ["heartchambers_highres", "total"]  # high-quality heart + veins from total

    for task in tasks_to_run:
        seg_data, affine = run_totalsegmentator(ct_path, task=task, fast=(task == "total"))
        cmap = class_map.get(task, {})
        spacing = np.abs(np.diag(affine))[:3]
        print(f"🧩 {task}: {len(cmap)} labels")

        for label_id in np.unique(seg_data):
            if int(label_id) == 0:
                continue

            # resolve label name robustly (id->name or name->id)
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
            if lname == "heart":
                continue

            # If we're in 'total', keep only vein/vena/cava structures
            if task == "total":
                if not any(s in lname for s in TOTAL_ALLOW_SUBSTRINGS):
                    continue

            # avoid duplicates if the same-named structure shows up in both tasks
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

                # unwrap (pre-affine) with the same routine you liked
                mesh_uv, uvs = unwrap_with_xatlas(mesh)

                # export OBJ with UVs only (affine applied to geometry at save-time)
                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                save_obj_with_uvs_only(mesh_uv, uvs, out_obj, affine)

                processed_names.add(lname)

            except Exception as e:
                print(f"❌ Failed {label_name}: {e}")

    print("✅ Exported heartchambers_highres meshes + (veins from total) as OBJ (UVs only, no textures).")

if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes_uv_only"
    main(ct_path, output_dir)
