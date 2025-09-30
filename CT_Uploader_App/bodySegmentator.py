import os
import numpy as np
import nibabel as nib
from skimage import measure
import trimesh
import xatlas
from scipy.ndimage import gaussian_filter
from totalsegmentator.python_api import totalsegmentator
import shutil

# ---------------------------
# Run TotalSegmentator v2
# ---------------------------
# ---------------------------
# Run TotalSegmentator v2
# ---------------------------
def run_totalsegmentator(ct_path, seg_output_dir, task="total", fast=False):
    """
    Runs TotalSegmentator v2 on the given CT scan.
    Produces segmentation masks (one NIfTI per structure) in seg_output_dir.
    Available tasks in v2 include: "total", "heart", "lung_vessels", etc.
    """
    # Clear the segmentation directory first
    if os.path.exists(seg_output_dir):
        shutil.rmtree(seg_output_dir)
    os.makedirs(seg_output_dir, exist_ok=True)

    print(f"🟢 Running TotalSegmentator v2 ({task}) on {ct_path} ...")

    totalsegmentator(
        ct_path,
        seg_output_dir,
        task=task,
        fast=fast
    )

    print("✅ TotalSegmentator v2 completed.")
    return seg_output_dir
# ---------------------------
# Load NIfTI
# ---------------------------
def load_nifti(filepath):
    img = nib.load(filepath)
    return img.get_fdata(), img.affine

# ---------------------------
# Save mesh to OBJ (with normals fixed)
# ---------------------------

import numpy as np
import trimesh
import xatlas

def save_to_obj(verts, faces, output_path, orig_normals=None):
    verts = np.asarray(verts, dtype=np.float32, order="C")
    faces = np.asarray(faces, dtype=np.uint32, order="C")

    mesh = trimesh.Trimesh(vertices=verts, faces=faces, process=False)
    mesh.fix_normals()
    normals = np.asarray(mesh.vertex_normals, dtype=np.float32, order="C")

    # If marching_cubes gave us normals, prefer those
    if orig_normals is not None:
        normals = np.asarray(orig_normals, dtype=np.float32, order="C")

    try:
        vmapping, new_indices, uvs = xatlas.parametrize(verts, faces, normals=normals)

        if uvs.ndim == 2 and uvs.shape[1] == 2:
            # New vertex set + faces + uvs directly
            verts_new   = verts[vmapping]
            faces_new   = new_indices
            uvs_new     = uvs
            normals_new = normals[vmapping]

        elif uvs.ndim == 3 and uvs.shape[1:] == (3, 2):
            # Per-face-vertex UVs (older binding)
            verts_new   = verts[new_indices.reshape(-1)]
            faces_new   = np.arange(len(verts_new), dtype=np.uint32).reshape(-1, 3)
            uvs_new     = uvs.reshape(-1, 2)
            normals_new = normals[new_indices.reshape(-1)]
        else:
            raise RuntimeError(f"Unexpected UV shape: {uvs.shape}")

        # Normalize UVs to [0,1]
        uv_min = uvs_new.min(axis=0)
        uv_max = uvs_new.max(axis=0)
        uvs_new = (uvs_new - uv_min) / np.maximum((uv_max - uv_min), 1e-8)

        # Build mesh with proper normals + UVs
        mesh = trimesh.Trimesh(vertices=verts_new,
                               faces=faces_new,
                               process=False,
                               vertex_normals=normals_new)
        mesh.visual = trimesh.visual.texture.TextureVisuals(uv=uvs_new)

    except Exception as e:
        print(f"⚠️ UV unwrap failed, exporting without UVs: {e}")
        mesh.visual = None
        mesh.fix_normals()

    mesh.export(output_path, file_type="obj",
                include_normals=True, include_texture=True)
    print(f"💾 Saved mesh with {'UVs + ' if mesh.visual is not None else ''}normals: {output_path}")

# ---------------------------
# Main
# ---------------------------
def main(ct_path, output_dir):  
    seg_dir = "scanToObjOutput/segmentationMask"
    os.makedirs(output_dir, exist_ok=True)

    # Step 1: Run segmentation (default task="total")
    run_totalsegmentator(ct_path, seg_dir, task="heartchambers_highres", fast=False)

    # Step 2: Process each segmentation mask
    for file in os.listdir(seg_dir):
        if not file.endswith(".nii.gz"):
            continue

        label_name = file.replace(".nii.gz", "")
        print(f"\n🔹 Processing {label_name}")

        seg_data, affine = load_nifti(os.path.join(seg_dir, file))
        binary_mask = seg_data > 0.5

        if not binary_mask.any():
            print(f"⚠️ Skipping {label_name} (empty mask)")
            continue

        spacing = np.abs(np.diag(affine))[:3]

        try:
            # Smoothed mesh (apply Gaussian blur before marching cubes)
            smoothed = gaussian_filter(binary_mask.astype(np.float32), sigma=1)
            verts_smooth, faces_smooth, normals, values = measure.marching_cubes(
                smoothed,
                level=0.5,
                spacing=spacing
            )
            save_to_obj(
                verts_smooth,
                faces_smooth,
                os.path.join(output_dir, f"{label_name}_smooth.obj")
            )

        except Exception as e:
            print(f"❌ Failed mesh for {label_name}: {e}")

    print("✅ All meshes processed.")
    return True

# ---------------------------
# Run example
# ---------------------------
if __name__ == "__main__":
    # Replace with your CT scan path
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes"
    main(ct_path, output_dir)
