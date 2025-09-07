import os
import numpy as np
import nibabel as nib
from skimage import measure
import trimesh
from totalsegmentator.python_api import totalsegmentator 






def set_model_dir(model_dir="models/totalsegmentator"):
    """
    Ensures TOTALSEG_HOME_DIR is set.
    If models are pre-downloaded to model_dir using CLI, TotalSegmentator will use them.
    """
    os.makedirs(model_dir, exist_ok=True)
    os.environ["TOTALSEG_HOME_DIR"] = os.path.abspath(model_dir)
    print(f"ℹ️ Using model directory: {model_dir}")


# ---------------------------
# Run TotalSegmentator
# ---------------------------
def run_totalsegmentator(ct_path, seg_output_dir, task="total", fast=True):
    """
    Runs TotalSegmentator on the given CT scan.
    Produces segmentation masks (one NIfTI per organ) in seg_output_dir.
    """
    os.makedirs(seg_output_dir, exist_ok=True)
    print(f"🟢 Running TotalSegmentator on {ct_path} ...")

    totalsegmentator(
        ct_path,            # input image
        seg_output_dir,     # output folder
        task=task,
        fast=fast
    )

    print("✅ TotalSegmentator completed.")
    return seg_output_dir


# ---------------------------
# Load NIfTI
# ---------------------------
def load_nifti(filepath):
    img = nib.load(filepath)
    return img.get_fdata(), img.affine


# ---------------------------
# Save mesh to OBJ
# ---------------------------
def save_to_obj(verts, faces, output_path):
    mesh = trimesh.Trimesh(vertices=verts, faces=faces, process=False)
    mesh.export(output_path)
    print(f"💾 Saved mesh: {output_path}")


# ---------------------------
# Main
# --------------------------
def main(ct_path, output_dir):


    # sets model directory 
    set_model_dir(model_dir="models/totalsegmentator")

    seg_dir = "scanToObjOutput/segmentationMask"

    os.makedirs(output_dir, exist_ok=True)

    # Step 1: Run segmentation
    run_totalsegmentator(ct_path, seg_dir, task="total", fast=True)

    # Step 2: Process each organ mask
    for file in os.listdir(seg_dir):
        if not file.endswith(".nii.gz"):
            continue

        label_name = file.replace(".nii.gz", "")
        print(f"\n🔹 Processing {label_name}")

        seg_data, affine = load_nifti(os.path.join(seg_dir, file))
        binary_mask = seg_data > 0.5  # each file is already a mask

        if not binary_mask.any():
            print(f"⚠️ Skipping {label_name} (empty mask)")
            continue

        spacing = np.abs(np.diag(affine))[:3]

        try:
            verts, faces, normals, values = measure.marching_cubes(
                binary_mask.astype(np.float32),
                level=0.5,
                spacing=spacing
            )
            save_to_obj(verts, faces, os.path.join(output_dir, f"{label_name}.obj"))
        except Exception as e:
            print(f"❌ Failed mesh for {label_name}: {e}")
    print("✅ All meshes processed.")
    return True

