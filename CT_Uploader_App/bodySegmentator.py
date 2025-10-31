import os
import json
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
# 3D Texture Export Config
# ===============================
EXPORT_VOLUME_3DTEX   = True   # toggle the exporter on/off
VOLUME_HU_MIN         = -1000  # HU window min used for normalization
VOLUME_HU_MAX         =  2000  # HU window max used for normalization
VOLUME_MAX_DIM        = 320    # downsample by striding so max(X,Y,Z) <= this (None = no downsample)
VOLUME_FORMAT_R8      = True   # True=R8, False=RHalf (bytes writer below implements R8)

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
# Volume → Texture3D raw export
# ===============================
def _compute_stride_for_max_dim(shape_xyz, max_dim):
    """Return integer strides for (Z,Y,X) slicing so that max dim <= max_dim by simple subsampling."""
    if max_dim is None:
        return (1, 1, 1)
    z, y, x = shape_xyz  # nib typically returns (Z,Y,X)
    sx = max(1, int(np.ceil(x / max_dim)))
    sy = max(1, int(np.ceil(y / max_dim)))
    sz = max(1, int(np.ceil(z / max_dim)))
    return (sz, sy, sx)

def export_volume_3dtex(ct_path, output_dir,
                        hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
                        max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8):
    """
    Writes:
      - ct_volume.bytes : raw scalar data (R channel), normalized to [0,1] (R8 by default)
      - ct_volume.json  : { shape:[X,Y,Z], order:"ZYX", spacing:[sx,sy,sz], hu_min, hu_max }
    """
    print("🧊 Loading CT for 3D texture export:", ct_path)
    img = nib.load(ct_path)
    vol = img.get_fdata(dtype=np.float32)  # (Z,Y,X)
    spacing_zyx = img.header.get_zooms()[:3]  # (Z,Y,X) mm

    # Downsample by stride to keep memory reasonable (keeps alignment simple)
    sz, sy, sx = _compute_stride_for_max_dim(vol.shape, max_dim)
    if (sz, sy, sx) != (1, 1, 1):
        print(f"🔻 Downsampling by stride (z,y,x)=({sz},{sy},{sx})")
        vol = vol[::sz, ::sy, ::sx]
        spacing_zyx = (spacing_zyx[0] * sz, spacing_zyx[1] * sy, spacing_zyx[2] * sx)

    # Normalize HU → [0,1] for R8
    print(f"🎚️ Normalizing HU to [0,1] using window: [{hu_min}, {hu_max}]")
    vol = (vol - hu_min) / (hu_max - hu_min)
    vol = np.clip(vol, 0.0, 1.0)

    # Reorder meta to (X,Y,Z) for Unity convenience (we keep the raw array as-is in ZYX order)
    Z, Y, X = vol.shape
    shape_xyz = (X, Y, Z)
    spacing_xyz = (spacing_zyx[2], spacing_zyx[1], spacing_zyx[0])

    raw_path  = os.path.join(output_dir, "ct_volume.bytes")
    meta_path = os.path.join(output_dir, "ct_volume.json")

    # Write bytes
    if use_r8:
        as_uint8 = (vol * 255.0 + 0.5).astype(np.uint8)  # still in ZYX memory order
        as_uint8.tofile(raw_path)
    else:
        # For RHalf you'd need to write 16-bit half floats; Python doesn't have a native half dtype.
        # You could use np.float16 and turn that into bytes, then in Unity use TextureFormat.RHalf.
        as_f16 = vol.astype(np.float16)
        as_f16.tofile(raw_path)

    meta = {
        "shape": [int(shape_xyz[0]), int(shape_xyz[1]), int(shape_xyz[2])],  # (X,Y,Z)
        "order": "ZYX",               # how ct_volume.bytes is stored in memory
        "spacing": [float(spacing_xyz[0]), float(spacing_xyz[1]), float(spacing_xyz[2])],  # mm
        "hu_min": float(hu_min),
        "hu_max": float(hu_max),
        # Optional hints for alignment (useful when building worldToVolume)
        "note": "Bytes are stored as Z-major (ZYX). Shape in this JSON is reported as (X,Y,Z) for Unity convenience."
    }
    with open(meta_path, "w") as f:
        json.dump(meta, f, indent=2)

    vox_count = int(X * Y * Z)
    bpp = 1 if use_r8 else 2
    size_mb = vox_count * bpp / (1024 * 1024)
    print(f"💾 Wrote 3D texture: {raw_path} ({size_mb:.1f} MB), meta: {meta_path}")

# ===============================
# Main — task selection
#   - "heart"  -> only heartchambers_highres
#   - "total"  -> ONLY total, include EVERYTHING (no filtering, no skips)
#   - other    -> comma-separated list of tasks
# ===============================
def main(ct_path, output_dir, segmentation_task="heart"):
    os.makedirs(output_dir, exist_ok=True)

    # --- Export the 3D volume texture first (once) ---
    if EXPORT_VOLUME_3DTEX:
        export_volume_3dtex(
            ct_path,
            output_dir,
            hu_min=VOLUME_HU_MIN,
            hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM,
            use_r8=VOLUME_FORMAT_R8
        )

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

        # spacing from affine diagonal (may be negative depending on orientation)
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

            # Keep EVERYTHING when task == "total" (no filtering)

            # De-dupe across tasks by name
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
