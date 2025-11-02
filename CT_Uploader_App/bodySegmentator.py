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
EXPORT_VOLUME_3DTEX   = True    # toggle the exporter on/off
VOLUME_HU_MIN         = -1000   # HU window min used for normalization
VOLUME_HU_MAX         =  2000   # HU window max used for normalization
VOLUME_MAX_DIM        = 320     # downsample by striding so max(X,Y,Z) <= this (None = no downsample)
VOLUME_FORMAT_R8      = True    # True=R8, False=RHalf (bytes writer below implements R8)

# ===============================
# TotalSegmentator
# ===============================
def run_totalsegmentator(ct_path, task="heartchambers_highres", fast=False):
    print(f"🟢 Running TotalSegmentator task: {task}")
    seg_img = totalsegmentator(ct_path, output=None, task=task, fast=fast)
    print(f"✅ Segmentation done ({task})")
    # Return data in original voxel space and the affine to map it to world space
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
        # Vertices are in VOXEL space (i,j,k), apply affine to get WORLD space (x,y,z)
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
        
        # Fix winding order if affine has negative determinant (flipped coordinate system)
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
# Helpers for 3D texture export
# ===============================
def _compute_stride_for_max_dim(shape_zyx, max_dim):
    """Return integer strides for (Z,Y,X) slicing so that max dim <= max_dim by simple subsampling."""
    if max_dim is None:
        return (1, 1, 1)
    z, y, x = shape_zyx  # nib returns (Z,Y,X)
    sx = max(1, int(np.ceil(x / max_dim)))
    sy = max(1, int(np.ceil(y / max_dim)))
    sz = max(1, int(np.ceil(z / max_dim)))
    return (sz, sy, sx)

def _compute_ct_bounds_from_affine(shape_xyz, affine_4x4, stride_xyz=(1,1,1)):
    """
    shape_xyz: (X, Y, Z) of the (possibly downsampled) volume
    affine_4x4: 4x4 mapping voxel indices (i,j,k,1) -> CT/world coords (x,y,z,1)
    stride_xyz: (sx, sy, sz) downsample steps applied along X,Y,Z
    Returns (min_xyz, max_xyz) in CT/world coords, consistent with meshed OBJs.
    """
    X, Y, Z = shape_xyz
    sx, sy, sz = stride_xyz

    # Apply stride to index->world mapping: A' = A @ diag([sx,sy,sz,1])
    S = np.eye(4, dtype=np.float64)
    S[0, 0] = sx
    S[1, 1] = sy
    S[2, 2] = sz
    A = affine_4x4 @ S

    corners_ijk = np.array([
        [0,   0,   0],
        [X-1, 0,   0],
        [0,   Y-1, 0],
        [0,   0,   Z-1],
        [X-1, Y-1, 0],
        [X-1, 0,   Z-1],
        [0,   Y-1, Z-1],
        [X-1, Y-1, Z-1],
    ], dtype=np.float64)

    corners_h = np.c_[corners_ijk, np.ones((8, 1), dtype=np.float64)]
    corners_xyz = (A @ corners_h.T).T[:, :3]

    mn = corners_xyz.min(axis=0)
    mx = corners_xyz.max(axis=0)
    return mn.astype(float), mx.astype(float)

# ===============================
# Volume → Texture3D raw export (writes ct_bounds)
# ===============================
def export_volume_3dtex(ct_path, output_dir,
                        hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
                        max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
                        affine_override=None):
    """
    Writes:
      - ct_volume.bytes : raw scalar data (R channel), normalized to [0,1] (R8 by default)
      - ct_volume.json  : {
            shape:[X,Y,Z], order:"ZYX", spacing:[sx,sy,sz],
            hu_min, hu_max, dtype:"R8"/"RHalf",
            ct_bounds:{min:[x,y,z], max:[x,y,z]}
        }

    If affine_override is provided, use it for ct_bounds (must match the affine used for meshed OBJs).
    Otherwise, fall back to nibabel's img.affine.
    """
    print("🧊 Loading CT for 3D texture export:", ct_path)
    img = nib.load(ct_path)
    vol = img.get_fdata(dtype=np.float32)  # (Z,Y,X)
    spacing_zyx = img.header.get_zooms()[:3]  # (Z,Y,X) mm
    
    # *** Use the 'golden' affine from the segmentation task ***
    base_affine = img.affine if affine_override is None else affine_override

    # Downsample by stride to keep memory reasonable (simple striding)
    Z0, Y0, X0 = vol.shape
    sz, sy, sx = _compute_stride_for_max_dim((Z0, Y0, X0), max_dim)
    if (sz, sy, sx) != (1, 1, 1):
        print(f"🔻 Downsampling by stride (z,y,x)=({sz},{sy},{sx})")
        vol = vol[::sz, ::sy, ::sx]
        spacing_zyx = (spacing_zyx[0] * sz, spacing_zyx[1] * sy, spacing_zyx[2] * sx)

    # Normalize HU → [0,1] for R8 path (RHalf path would skip clipping if you prefer)
    print(f"🎚️ Normalizing HU to [0,1] using window: [{hu_min}, {hu_max}]")
    vol = (vol - hu_min) / (hu_max - hu_min)
    vol = np.clip(vol, 0.0, 1.0)

    # Reorder meta to (X,Y,Z) for Unity convenience (bytes remain Z,Y,X)
    Z, Y, X = vol.shape
    shape_xyz = (X, Y, Z)
    spacing_xyz = (spacing_zyx[2], spacing_zyx[1], spacing_zyx[0])

    # Compute ct_bounds using the SAME affine as meshing and the X/Y/Z strides
    ct_min, ct_max = _compute_ct_bounds_from_affine(
        shape_xyz=shape_xyz,
        affine_4x4=base_affine,
        stride_xyz=(sx, sy, sz)    # note stride order here is X,Y,Z
    )

    raw_path  = os.path.join(output_dir, "ct_volume.bytes")
    meta_path = os.path.join(output_dir, "ct_volume.json")

    # Write bytes
    if use_r8:
        as_uint8 = (vol * 255.0 + 0.5).astype(np.uint8)  # still Z,Y,X memory order
        as_uint8.tofile(raw_path)
        dtype_str = "R8"
    else:
        as_f16 = vol.astype(np.float16)
        as_f16.tofile(raw_path)
        dtype_str = "RHalf"

    meta = {
        "shape":   [int(shape_xyz[0]), int(shape_xyz[1]), int(shape_xyz[2])],  # (X,Y,Z)
        "order":   "ZYX",            # how ct_volume.bytes is stored in memory
        "spacing": [float(spacing_xyz[0]), float(spacing_xyz[1]), float(spacing_xyz[2])],  # mm
        "hu_min":  float(hu_min),
        "hu_max":  float(hu_max),
        "dtype":   dtype_str,
        "ct_bounds": {
            "min": [float(ct_min[0]), float(ct_min[1]), float(ct_min[2])],
            "max": [float(ct_max[0]), float(ct_max[1]), float(ct_max[2])]
        },
        "note": "Bytes are Z-major (ZYX). Bounds are in the same CT/world space as meshed OBJ vertices."
    }

    with open(meta_path, "w") as f:
        json.dump(meta, f, indent=2)

    vox_count = int(X * Y * Z)
    bpp = 1 if use_r8 else 2
    size_mb = vox_count * bpp / (1024 * 1024)
    print(f"💾 Wrote 3D texture: {raw_path} ({size_mb:.1f} MB), meta: {meta_path}")

# ===============================
# Main — task selection
#    - "heart"  -> only heartchambers_highres
#    - "total"  -> ONLY total, include EVERYTHING (no filtering, no skips)
#    - other    -> comma-separated list of tasks
# ===============================
def main(ct_path, output_dir, segmentation_task="heart"):
    os.makedirs(output_dir, exist_ok=True)

    # --- First: run one task to obtain the single, consistent affine ---
    # This affine will be used for ALL mesh exports and the 3D texture bounds
    first_task = "heartchambers_highres" if segmentation_task in ("heart", "total") else segmentation_task.split(",")[0].strip()
    
    print(f"--- Running first task '{first_task}' to establish coordinate system ---")
    seg_data_for_affine, affine_for_save = run_totalsegmentator(ct_path, task=first_task, fast=False)
    print(f"--- Using affine from '{first_task}' for all exported files ---")

    # --- Export the 3D volume texture (once), using the SAME affine as meshes ---
    if EXPORT_VOLUME_3DTEX:
        export_volume_3dtex(
            ct_path,
            output_dir,
            hu_min=VOLUME_HU_MIN,
            hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM,
            use_r8=VOLUME_FORMAT_R8,
            affine_override=affine_for_save  # <— ensures ct_bounds match OBJ vertices
        )

    print("🧹 Clearing old OBJ files...")
    for f in os.listdir(output_dir):
        if f.lower().endswith(".obj"):
            try:
                os.remove(os.path.join(output_dir, f))
            except Exception as e:
                print(f"⚠️ Could not delete {f}: {e}")

    # Determine which tasks to run
    task_str = str(segmentation_task).strip().lower()
    if task_str == "heart":
        tasks_to_run = ["heartchambers_highres"]
    elif task_str == "total":
        tasks_to_run = ["total"]
    else:
        tasks_to_run = [t.strip() for t in str(segmentation_task).split(",") if t.strip()]

    processed_names = set()
    seeded = {first_task} # We've already run this task

    def process_task(task, seg_data, affine):
        # This function now receives the 'golden' affine_for_save for *all* tasks
        cmap = class_map.get(task, {})
        print(f"🧩 Using {len(cmap)} labels for task '{task}'")

        # --- THIS WAS THE BUG ---
        # spacing = np.abs(np.diag(affine))[:3] # <-- DO NOT USE SPACING HERE
        # --- END BUG ---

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

            if lname in processed_names:
                continue

            print(f"🔹 Meshing {task}: {label_name}")
            mask = (seg_data == int(label_id))
            if not mask.any():
                continue

            try:
                smoothed = gaussian_filter(mask.astype(np.float32), sigma=SMOOTH_SIGMA)
                
                # --- THIS IS THE FIX ---
                # Run marching cubes on VOXEL INDICES (spacing=1,1,1)
                verts, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5, 
                    spacing=(1.0, 1.0, 1.0), # <-- Generate verts in voxel space
                    step_size=MARCHING_STEP, allow_degenerate=False
                )
                # --- END FIX ---
                
                mesh = trimesh.Trimesh(vertices=verts, faces=faces, process=False)

                if TAUBIN_OK and TAUBIN_ITERS > 0:
                    try:
                        filter_taubin(mesh, lamb=0.5, nu=-0.53, iterations=int(TAUBIN_ITERS))
                    except Exception as e:
                        print(f"⚠️ Taubin smoothing skipped: {e}")

                # Unwrap the VOXEL-SPACE mesh
                mesh_uv, uvs = unwrap_with_xatlas(mesh)
                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                
                # Save, passing the VOXEL-SPACE mesh and the AFFINE to transform it
                save_obj_with_uvs_only(mesh_uv, uvs, out_obj, affine=affine)

                processed_names.add(lname)

            except Exception as e:
                print(f"❌ Failed to mesh {label_name}: {e}")

    # Process the first task results we already have
    print(f"--- Processing task '{first_task}' (from initial run) ---")
    process_task(first_task, seg_data_for_affine, affine_for_save)

    # Process remaining tasks
    for task in tasks_to_run:
        if task in seeded:
            continue
        
        # Run TS, but we will IGNORE the affine it returns
        # We assume totalsegmentator always returns data in the same original voxel grid
        print(f"--- Running task '{task}' ---")
        seg_data, _ = run_totalsegmentator(ct_path, task=task, fast=False)
        
        # Process the new segmentation data using the original 'golden' affine
        print(f"--- Processing task '{task}' ---")
        process_task(task, seg_data, affine_for_save)

    print("✅ All segmentations processed, OBJ (UVs only) saved.")
    return True

if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes_uv_only"
    # "heart" -> only heartchambers_highres
    # "total" -> EVERYTHING from 'total'
    main(ct_path, output_dir, segmentation_task="total")