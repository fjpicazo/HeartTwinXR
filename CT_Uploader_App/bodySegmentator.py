import os
import numpy as np
import nibabel as nib
from skimage import measure
import trimesh
import xatlas
from scipy.ndimage import gaussian_filter
from totalsegmentator.python_api import totalsegmentator

# ---------------------------
# Run TotalSegmentator v2
# ---------------------------
def run_totalsegmentator(ct_path, seg_output_dir, task="total", fast=False):
    """
    Runs TotalSegmentator v2 on the given CT scan.
    Produces segmentation masks (one NIfTI per structure) in seg_output_dir.
    Available tasks in v2 include: "total", "heart", "lung_vessels", etc.
    """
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



def save_to_obj(verts, faces, output_path):
    # Build mesh without auto-processing (keep CT coordinates)
    mesh = trimesh.Trimesh(vertices=verts, faces=faces, process=False)

    # Compute normals
    mesh.fix_normals()
    _ = mesh.vertex_normals  # force compute

    # ---- UV unwrap via xatlas (defaults only in Python binding) ----
    try:
        vmapping, indices, uvs = xatlas.parametrize(mesh.vertices, mesh.faces)

        # xatlas returns UVs per-face-vertex; flatten if needed
        if uvs.ndim == 3 and uvs.shape[1:] == (3, 2):
            # Flatten per-face UVs into per-vertex
            uvs_flat = uvs.reshape(-1, 2)
            verts_flat = mesh.vertices[indices.reshape(-1)]
            faces_flat = np.arange(len(uvs_flat)).reshape(-1, 3)

            mesh = trimesh.Trimesh(vertices=verts_flat,
                                   faces=faces_flat,
                                   process=False)
            mesh.visual.uv = uvs_flat
        else:
            mesh.visual.uv = uvs

        # Attach texture visual so UVs are exported
        mesh.visual = trimesh.visual.texture.TextureVisuals(uv=mesh.visual.uv)

    except Exception as e:
        print(f"⚠️ UV unwrap failed, exporting without UVs: {e}")
        mesh.visual = None

    # Export OBJ with normals + UVs
    mesh.export(output_path, file_type="obj", include_normals=True, include_texture=True)
    print(f"💾 Saved mesh with UVs + normals: {output_path}")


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
