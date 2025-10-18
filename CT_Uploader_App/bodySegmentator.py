import os
import numpy as np
import nibabel as nib
from skimage import measure
import trimesh
import xatlas
from scipy.ndimage import gaussian_filter
from totalsegmentator.python_api import totalsegmentator
from trimesh import repair


# ---------------------------
# Run TotalSegmentator v2 (in-memory)
# ---------------------------
def run_totalsegmentator(ct_path, task="heartchambers_highres", fast=False):
    print(f"🟢 Running TotalSegmentator (in-memory: {task}) ...")
    seg_img = totalsegmentator(ct_path, output=None, task=task, fast=fast)
    print(f"✅ Segmentation done ({task}).")
    return seg_img.get_fdata(), seg_img.affine


# ---------------------------
# Mesh cleaning helpers
# ---------------------------
def clean_and_orient(mesh: trimesh.Trimesh) -> trimesh.Trimesh:
    mesh.remove_degenerate_faces()
    mesh.remove_duplicate_faces()
    mesh.remove_unreferenced_vertices()
    repair.fix_normals(mesh)

    try:
        vol = mesh.volume
        if vol is not None and vol < 0:  # inward pointing
            mesh.invert()
    except Exception:
        pass
    return mesh


def apply_affine_and_rewind(verts, faces, affine):
    verts_h = np.c_[verts, np.ones((len(verts), 1), dtype=verts.dtype)]
    verts_w = (affine @ verts_h.T).T[:, :3].astype(np.float32)

    if np.linalg.det(affine[:3, :3]) < 0:
        faces = faces[:, [0, 2, 1]]  # flip winding
    return verts_w, faces


# ---------------------------
# Save mesh to OBJ (with UV unwrap + fixed normals)
# ---------------------------
def save_to_obj(verts, faces, output_path, affine=None):
    if affine is not None:
        verts, faces = apply_affine_and_rewind(verts, faces, affine)

    base = trimesh.Trimesh(vertices=np.asarray(verts, np.float32),
                           faces=np.asarray(faces, np.uint32),
                           process=False)
    base = clean_and_orient(base)
    repair.fix_normals(base)
    _ = base.vertex_normals

    final_mesh = base

    try:
        vmapping, new_indices, uvs = xatlas.parametrize(
            base.vertices, base.faces, normals=base.vertex_normals
        )

        if uvs.ndim == 2 and uvs.shape[1] == 2:
            verts_new = base.vertices[vmapping]
            faces_new = new_indices
            uvs_new = uvs
        else:
            raise RuntimeError(f"Unexpected UV shape: {uvs.shape}")

        # Normalize UVs
        uv_min, uv_max = uvs_new.min(axis=0), uvs_new.max(axis=0)
        uvs_new = (uvs_new - uv_min) / np.maximum(uv_max - uv_min, 1e-8)

        final_mesh = trimesh.Trimesh(vertices=verts_new, faces=faces_new, process=False)
        repair.fix_normals(final_mesh)
        _ = final_mesh.vertex_normals
        final_mesh.visual = trimesh.visual.texture.TextureVisuals(uv=uvs_new)
    except Exception as e:
        print(f"⚠️ UV unwrap failed, exporting without UVs: {e}")

    final_mesh.export(output_path, file_type="obj", include_normals=True, include_texture=True)
    print(f"💾 Saved mesh: {output_path}")


# ---------------------------
# Main entry — supports multiple segmentations
# ---------------------------
def main(ct_path, output_dir, segmentation_task="heart"):
    os.makedirs(output_dir, exist_ok=True)

    # Map GUI options to real tasks
    tasks_to_run = []
    if segmentation_task == "total":
        tasks_to_run = ["total", "heartchambers_highres"]
    elif segmentation_task == "heart":
        tasks_to_run = ["heartchambers_highres"]
    else:
        # Custom comma-separated list (optional future use)
        if isinstance(segmentation_task, str):
            tasks_to_run = [t.strip() for t in segmentation_task.split(",")]
        else:
            tasks_to_run = list(segmentation_task)

    # ---------------------------
    # Run each segmentation task in-memory
    # ---------------------------
    all_labels = {}
    affine = None

    for task in tasks_to_run:
        seg_data, affine = run_totalsegmentator(ct_path, task=task, fast=False)
        for label_id in np.unique(seg_data):
            if label_id == 0:
                continue
            all_labels[(task, int(label_id))] = seg_data == label_id

    # ---------------------------
    # Convert each label to mesh
    # ---------------------------
    spacing = np.abs(np.diag(affine))[:3]
    for (task, label_id), mask in all_labels.items():
        label_name = f"{task}_label_{label_id}"
        print(f"🔹 Meshing {label_name} ...")

        if not mask.any():
            continue

        try:
            smoothed = gaussian_filter(mask.astype(np.float32), sigma=1)
            verts, faces, _, _ = measure.marching_cubes(
                smoothed, level=0.5, spacing=spacing, gradient_direction="descent"
            )
            save_to_obj(
                verts,
                faces,
                os.path.join(output_dir, f"{label_name}.obj"),
                affine=affine
            )
        except Exception as e:
            print(f"❌ Failed to mesh {label_name}: {e}")

    print("✅ All segmentations processed and saved.")
    return True


# ---------------------------
# Run example
# ---------------------------
if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes"
    main(ct_path, output_dir, segmentation_task="total")
