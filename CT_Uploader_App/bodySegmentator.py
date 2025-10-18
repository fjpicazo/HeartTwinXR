import os
import numpy as np
import nibabel as nib
from skimage import measure
import trimesh
import xatlas
from scipy.ndimage import gaussian_filter
from totalsegmentator.python_api import totalsegmentator
import shutil
from trimesh import repair

# ---------------------------
# Run TotalSegmentator v2
# ---------------------------
def run_totalsegmentator(ct_path, seg_output_dir, task="total", fast=False):
    os.makedirs(seg_output_dir, exist_ok=True)

    print(f"🟢 Running TotalSegmentator v2 ({task}) on {ct_path} ...")
    totalsegmentator(ct_path, seg_output_dir, task=task, fast=fast)
    print(f"✅ TotalSegmentator v2 ({task}) completed.")
    return seg_output_dir

# ---------------------------
# Load NIfTI
# ---------------------------
def load_nifti(filepath):
    img = nib.load(filepath)
    return img.get_fdata(), img.affine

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

    # Build base mesh (keep coordinates as-is)
    base = trimesh.Trimesh(vertices=np.asarray(verts, np.float32),
                           faces=np.asarray(faces, np.uint32),
                           process=False)
    base = clean_and_orient(base)

    # ✅ Ensure normals are computed
    repair.fix_normals(base)     # consistent winding, outward
    _ = base.vertex_normals      # force calculation of per-vertex normals

    final_mesh = base

    # Try UV unwrap
    try:
        vmapping, new_indices, uvs = xatlas.parametrize(
            base.vertices, base.faces, normals=base.vertex_normals
        )

        if uvs.ndim == 2 and uvs.shape[1] == 2:
            verts_new = base.vertices[vmapping]
            faces_new = new_indices
            uvs_new   = uvs
        else:
            raise RuntimeError(f"Unexpected UV shape: {uvs.shape}")

        # Normalize UVs [0,1]
        uv_min = uvs_new.min(axis=0)
        uv_max = uvs_new.max(axis=0)
        uvs_new = (uvs_new - uv_min) / np.maximum(uv_max - uv_min, 1e-8)

        final_mesh = trimesh.Trimesh(vertices=verts_new,
                                     faces=faces_new,
                                     process=False)
        repair.fix_normals(final_mesh)
        _ = final_mesh.vertex_normals  # compute normals
        final_mesh.visual = trimesh.visual.texture.TextureVisuals(uv=uvs_new)

    except Exception as e:
        print(f"⚠️ UV unwrap failed, exporting without UVs: {e}")

    # ✅ Export with normals + UVs if available
    final_mesh.export(output_path, file_type="obj",
                      include_normals=True, include_texture=True)
    print(f"💾 Saved mesh with normals{' + UVs' if final_mesh.visual else ''}: {output_path}")

# ---------------------------
# Main
# ---------------------------
def main(ct_path, output_dir, segmentation_task="heartchambers_highres"):  
    seg_dir = "scanToObjOutput/segmentationMask"
    

    # Clear old segmentation masks if exist and clear output dir
    if os.path.exists(seg_dir):
        print("🧹 Clearing old segmentation masks...")
        for f in os.listdir(seg_dir):
            path = os.path.join(seg_dir, f)
            try:
                if os.path.isfile(path) or os.path.islink(path):
                    os.unlink(path)
                elif os.path.isdir(path):
                    shutil.rmtree(path)
            except Exception as e:
                print(f"⚠️ Could not delete {path}: {e}")
    else:
        os.makedirs(seg_dir, exist_ok=True)

    os.makedirs(output_dir, exist_ok=True)

    if(segmentation_task == "total"):
        run_totalsegmentator(ct_path, seg_dir, task="total", fast=False)
        run_totalsegmentator(ct_path, seg_dir, task="heartchambers_highres", fast=False)
    elif(segmentation_task == "heart"):
        run_totalsegmentator(ct_path, seg_dir, task="heartchambers_highres", fast=False)
    

    for file in os.listdir(seg_dir):
        if not file.endswith(".nii.gz"):
            continue

        # 🫀 Skip the base "Heart" segmentation file so we only keep the segmented heart
        if file.lower().startswith("heart") and file.lower() == "heart.nii.gz":
            print("⏭️ Skipping overall Heart segmentation (not exporting Heart.obj)")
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
            smoothed = gaussian_filter(binary_mask.astype(np.float32), sigma=1)
            verts_smooth, faces_smooth, _, _ = measure.marching_cubes(
                smoothed,
                level=0.5,
                spacing=spacing,
                gradient_direction="descent"   # ensures outward normals
            )
            save_to_obj(
                verts_smooth,
                faces_smooth,
                os.path.join(output_dir, f"{label_name}.obj"),
                affine=affine
            )

        except Exception as e:
            print(f"❌ Failed mesh for {label_name}: {e}")

    print("✅ All meshes processed.")
    return True

# ---------------------------
# Run example
# ---------------------------
if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes"
    main(ct_path, output_dir)
