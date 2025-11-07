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
TAUBIN_ITERS      = 0  # DISABLED: Preserves exact vertex positions from marching cubes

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
def clean_and_orient(mesh: trimesh.Trimesh, minimal=True) -> trimesh.Trimesh:
    """
    Clean mesh with minimal vertex position changes.
    If minimal=True, only removes degenerate faces (preserves all vertices).
    """
    if minimal:
        # Minimal cleaning: only remove degenerate faces, preserve all vertices
        mesh.remove_degenerate_faces()
        repair.fix_normals(mesh)
    else:
        # Full cleaning (original behavior)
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
# Simple UV generation (no vertex duplication)
# ===============================
def generate_simple_uvs(mesh: trimesh.Trimesh):
    """
    Generate simple planar UVs without modifying vertex positions.
    Projects vertices onto XY plane for UV coordinates.
    """
    if len(mesh.vertices) == 0:
        return np.zeros((0, 2), dtype=np.float32)
    
    # Project vertices onto XY plane for UVs (simple planar mapping)
    # This preserves all vertex positions exactly
    uvs = mesh.vertices[:, :2].copy().astype(np.float32)
    
    # Normalize to [0,1]
    uv_min = uvs.min(axis=0)
    uv_max = uvs.max(axis=0)
    uv_range = uv_max - uv_min
    uv_range = np.maximum(uv_range, 1e-8)  # Avoid division by zero
    uvs = (uvs - uv_min) / uv_range
    
    return uvs

# ===============================
# Export OBJ (geometry + UVs only; no textures/MTL)
# ===============================
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine):
    """
    Save OBJ file with UVs. 
    If affine is None, vertices are already in world space.
    If affine is provided, vertices are in voxel space and will be transformed.
    """
    if affine is not None:
        # Vertices are in VOXEL space (i,j,k), apply affine to get WORLD space (x,y,z)
        # NOTE: Unity will treat these as object-local space, so the GameObject transform
        # will convert them to world space. The CT bounds are in the same world space.
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
        
        # Debug: Log coordinate system info
        if len(mesh.vertices) > 0:
            vert_min = np.min(mesh.vertices, axis=0)
            vert_max = np.max(mesh.vertices, axis=0)
            vert_center = np.mean(mesh.vertices, axis=0)
            print(f"📐 OBJ vertex range (after affine): min=({vert_min[0]:.2f}, {vert_min[1]:.2f}, {vert_min[2]:.2f}), max=({vert_max[0]:.2f}, {vert_max[1]:.2f}, {vert_max[2]:.2f}), center=({vert_center[0]:.2f}, {vert_center[1]:.2f}, {vert_center[2]:.2f})")
        
        # Fix winding order if affine has negative determinant (flipped coordinate system)
        try:
            det = np.linalg.det(affine[:3, :3])
            if det < 0:
                print(f"⚠️  Affine has negative determinant ({det:.6f}), flipping face winding order")
                mesh.faces = mesh.faces[:, [0, 2, 1]]
            else:
                print(f"✅ Affine determinant: {det:.6f} (positive, no winding flip needed)")
        except Exception as e:
            print(f"⚠️  Could not check affine determinant: {e}")
            pass
    else:
        # Vertices are already in world space (affine was applied earlier)
        if len(mesh.vertices) > 0:
            vert_min = np.min(mesh.vertices, axis=0)
            vert_max = np.max(mesh.vertices, axis=0)
            print(f"📐 OBJ vertex range (already in world space): min=({vert_min[0]:.2f}, {vert_min[1]:.2f}, {vert_min[2]:.2f}), max=({vert_max[0]:.2f}, {vert_max[1]:.2f}, {vert_max[2]:.2f})")

    # Minimal cleaning: only remove degenerate faces (vertices already in final positions)
    mesh = clean_and_orient(mesh, minimal=True)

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
                        affine_override=None, segmentation_shape=None):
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
    
    # Debug: Log CT image dimensions and affine
    print(f"📐 CT image shape (Z,Y,X): {vol.shape}")
    print(f"📐 CT image native affine:\n{img.affine}")
    
    # *** Use the 'golden' affine from the segmentation task ***
    base_affine = img.affine if affine_override is None else affine_override
    
    # Debug: Log which affine is being used and check if they match
    if affine_override is not None:
        print(f"📐 Using affine_override (from segmentation task)")
        print(f"📐 Affine matrix:\n{base_affine}")
        if not np.allclose(img.affine, affine_override, atol=1e-6):
            print(f"⚠️  WARNING: CT image affine differs from segmentation affine!")
            print(f"📐 CT image affine:\n{img.affine}")
            print(f"📐 Segmentation affine:\n{affine_override}")
        else:
            print(f"✅ CT image affine matches segmentation affine")
    else:
        print(f"📐 Using CT image's native affine")
        print(f"📐 Affine matrix:\n{base_affine}")

    # Store original dimensions for bounds calculation
    Z0_orig, Y0_orig, X0_orig = vol.shape
    print(f"📐 Original CT volume shape (Z,Y,X): ({Z0_orig}, {Y0_orig}, {X0_orig})")
    
    # Downsample by stride to keep memory reasonable (simple striding)
    sz, sy, sx = _compute_stride_for_max_dim((Z0_orig, Y0_orig, X0_orig), max_dim)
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

    # CRITICAL FIX: Compute ct_bounds using SEGMENTATION dimensions (not CT volume dimensions)
    # Mesh vertices come from segmentation data, which may have different dimensions than CT volume
    # The segmentation shape is (Z,Y,X) in nibabel convention, convert to (X,Y,Z)
    if segmentation_shape is not None:
        # Segmentation shape is (Z,Y,X) from nibabel
        seg_Z, seg_Y, seg_X = segmentation_shape
        shape_xyz_for_bounds = (seg_X, seg_Y, seg_Z)  # Convert to (X,Y,Z) order
        print(f"📐 Using SEGMENTATION dimensions for CT bounds: ({seg_X}x{seg_Y}x{seg_Z})")
        print(f"📐 CT volume dimensions: ({X0_orig}x{Y0_orig}x{Z0_orig})")
        if (seg_X, seg_Y, seg_Z) != (X0_orig, Y0_orig, Z0_orig):
            print(f"⚠️  WARNING: Segmentation dimensions differ from CT volume dimensions!")
    else:
        # Fallback to CT volume dimensions if segmentation shape not provided
        shape_xyz_for_bounds = (X0_orig, Y0_orig, Z0_orig)
        print(f"📐 Using CT volume dimensions for CT bounds: ({X0_orig}x{Y0_orig}x{Z0_orig})")
    
    ct_min, ct_max = _compute_ct_bounds_from_affine(
        shape_xyz=shape_xyz_for_bounds,  # Use SEGMENTATION dimensions to match mesh vertices
        affine_4x4=base_affine,
        stride_xyz=(1, 1, 1)  # No stride for bounds - mesh vertices use original segmentation
    )
    print(f"📐 ⚠️  CT bounds calculated for SEGMENTATION volume ({shape_xyz_for_bounds[0]}x{shape_xyz_for_bounds[1]}x{shape_xyz_for_bounds[2]}), not downsampled ({X}x{Y}x{Z})")
    
    # Verify bounds with segmentation volume corners
    test_seg_min = np.array([0, 0, 0], dtype=np.float64)
    test_seg_max = np.array([shape_xyz_for_bounds[0]-1, shape_xyz_for_bounds[1]-1, shape_xyz_for_bounds[2]-1], dtype=np.float64)
    test_seg_min_world = (base_affine @ np.array([test_seg_min[0], test_seg_min[1], test_seg_min[2], 1.0]))[:3]
    test_seg_max_world = (base_affine @ np.array([test_seg_max[0], test_seg_max[1], test_seg_max[2], 1.0]))[:3]
    print(f"📐 Verify: Segmentation volume corner (0,0,0) -> world: ({test_seg_min_world[0]:.2f}, {test_seg_min_world[1]:.2f}, {test_seg_min_world[2]:.2f})")
    print(f"📐 Verify: Segmentation volume corner ({shape_xyz_for_bounds[0]-1},{shape_xyz_for_bounds[1]-1},{shape_xyz_for_bounds[2]-1}) -> world: ({test_seg_max_world[0]:.2f}, {test_seg_max_world[1]:.2f}, {test_seg_max_world[2]:.2f})")
    print(f"📐 CT bounds should match: min≈({test_seg_min_world[0]:.2f}, {test_seg_min_world[1]:.2f}, {test_seg_min_world[2]:.2f}), max≈({test_seg_max_world[0]:.2f}, {test_seg_max_world[1]:.2f}, {test_seg_max_world[2]:.2f})")
    
    # Debug: Log CT bounds and verify with sample voxel coordinates
    print(f"📐 CT Bounds: min=({ct_min[0]:.2f}, {ct_min[1]:.2f}, {ct_min[2]:.2f}), max=({ct_max[0]:.2f}, {ct_max[1]:.2f}, {ct_max[2]:.2f})")
    print(f"📐 CT Bounds size: ({ct_max[0]-ct_min[0]:.2f}, {ct_max[1]-ct_min[1]:.2f}, {ct_max[2]-ct_min[2]:.2f})")
    print(f"📐 Downsampling stride: (sx={sx}, sy={sy}, sz={sz})")
    print(f"📐 Volume shape (X,Y,Z): {shape_xyz}")
    
    # Verify bounds calculation with sample corners
    # Test corner (0,0,0) - should match CT bounds min
    test_corner_voxel = np.array([0, 0, 0], dtype=np.float64)
    test_corner_world = (base_affine @ np.array([test_corner_voxel[0]*sx, test_corner_voxel[1]*sy, test_corner_voxel[2]*sz, 1.0]))[:3]
    print(f"📐 Test: Voxel (0,0,0) with stride -> world: ({test_corner_world[0]:.2f}, {test_corner_world[1]:.2f}, {test_corner_world[2]:.2f})")
    
    # Test max corner (X-1, Y-1, Z-1) - should match CT bounds max
    test_max_voxel = np.array([X-1, Y-1, Z-1], dtype=np.float64)
    test_max_world = (base_affine @ np.array([test_max_voxel[0]*sx, test_max_voxel[1]*sy, test_max_voxel[2]*sz, 1.0]))[:3]
    print(f"📐 Test: Voxel ({X-1},{Y-1},{Z-1}) with stride -> world: ({test_max_world[0]:.2f}, {test_max_world[1]:.2f}, {test_max_world[2]:.2f})")
    
    # Test WITHOUT stride (like mesh vertices) to see the difference
    test_no_stride = (base_affine @ np.array([test_max_voxel[0], test_max_voxel[1], test_max_voxel[2], 1.0]))[:3]
    print(f"📐 Test: Voxel ({X-1},{Y-1},{Z-1}) WITHOUT stride -> world: ({test_no_stride[0]:.2f}, {test_no_stride[1]:.2f}, {test_no_stride[2]:.2f})")
    print(f"📐 ⚠️  NOTE: Mesh vertices use NO stride, but CT bounds account for stride! This may cause coordinate mismatch.")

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
    
    # Debug: Log segmentation data dimensions
    print(f"📐 Segmentation data shape: {seg_data_for_affine.shape} (should match original CT volume)")
    print(f"📐 Segmentation affine:\n{affine_for_save}")

    # --- Export the 3D volume texture (once), using the SAME affine as meshes ---
    # CRITICAL: Pass segmentation data shape to ensure CT bounds match segmentation dimensions
    if EXPORT_VOLUME_3DTEX:
        export_volume_3dtex(
            ct_path,
            output_dir,
            hu_min=VOLUME_HU_MIN,
            hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM,
            use_r8=VOLUME_FORMAT_R8,
            affine_override=affine_for_save,  # <— ensures ct_bounds match OBJ vertices
            segmentation_shape=seg_data_for_affine.shape  # Pass segmentation dimensions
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
                
                # --- MINIMAL PROCESSING: Preserve exact vertex positions from marching cubes ---
                # Run marching cubes on VOXEL INDICES (spacing=1,1,1)
                # NOTE: marching_cubes returns vertices in array order (Z, Y, X) for a (Z, Y, X) array
                verts, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5, 
                    spacing=(1.0, 1.0, 1.0), # <-- Generate verts in voxel space
                    step_size=MARCHING_STEP, allow_degenerate=False
                )
                
                # CRITICAL FIX: marching_cubes returns vertices in array order (Z, Y, X)
                # but the affine matrix expects (X, Y, Z) coordinates
                # Reorder from (Z, Y, X) to (X, Y, Z)
                # verts[:, 0] is Z, verts[:, 1] is Y, verts[:, 2] is X
                verts_xyz = np.column_stack([verts[:, 2], verts[:, 1], verts[:, 0]])  # (X, Y, Z)
                
                # Create mesh from marching cubes output (vertices in voxel space, now in X,Y,Z order)
                mesh = trimesh.Trimesh(vertices=verts_xyz, faces=faces, process=False)
                
                # Debug: Log original voxel space vertex positions (in X,Y,Z order)
                if len(mesh.vertices) > 0:
                    vert_min_voxel = np.min(mesh.vertices, axis=0)
                    vert_max_voxel = np.max(mesh.vertices, axis=0)
                    print(f"📐 '{label_name}' vertices (voxel space, X,Y,Z): min=({vert_min_voxel[0]:.1f}, {vert_min_voxel[1]:.1f}, {vert_min_voxel[2]:.1f}), max=({vert_max_voxel[0]:.1f}, {vert_max_voxel[1]:.1f}, {vert_max_voxel[2]:.1f})")
                    # Also log in original Z,Y,X order for reference
                    vert_min_zyx = np.min(verts, axis=0)
                    vert_max_zyx = np.max(verts, axis=0)
                    print(f"📐 '{label_name}' vertices (voxel space, Z,Y,X - original): min=({vert_min_zyx[0]:.1f}, {vert_min_zyx[1]:.1f}, {vert_min_zyx[2]:.1f}), max=({vert_max_zyx[0]:.1f}, {vert_max_zyx[1]:.1f}, {vert_max_zyx[2]:.1f})")
                
                # Debug: Log affine matrix being used
                print(f"📐 '{label_name}' using affine matrix:\n{affine}")
                
                # Apply affine transform IMMEDIATELY to preserve exact CT positions
                # Transform vertices from voxel space (X,Y,Z) to world space
                verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
                mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
                
                # Debug: Test a sample vertex transformation
                if len(mesh.vertices) > 0:
                    test_voxel = np.array([vert_min_voxel[0], vert_min_voxel[1], vert_min_voxel[2], 1.0])
                    test_world = (affine @ test_voxel)[:3]
                    print(f"📐 '{label_name}' test: voxel ({vert_min_voxel[0]:.1f}, {vert_min_voxel[1]:.1f}, {vert_min_voxel[2]:.1f}) -> world ({test_world[0]:.2f}, {test_world[1]:.2f}, {test_world[2]:.2f})")
                
                # Debug: Log world space vertex positions after affine
                if len(mesh.vertices) > 0:
                    vert_min_world = np.min(mesh.vertices, axis=0)
                    vert_max_world = np.max(mesh.vertices, axis=0)
                    vert_center_world = np.mean(mesh.vertices, axis=0)
                    print(f"📐 '{label_name}' vertices (world space, after affine): min=({vert_min_world[0]:.2f}, {vert_min_world[1]:.2f}, {vert_min_world[2]:.2f}), max=({vert_max_world[0]:.2f}, {vert_max_world[1]:.2f}, {vert_max_world[2]:.2f}), center=({vert_center_world[0]:.2f}, {vert_center_world[1]:.2f}, {vert_center_world[2]:.2f})")
                
                # Minimal cleaning: only remove degenerate faces, preserve all vertices
                mesh = clean_and_orient(mesh, minimal=True)
                
                # Skip UV unwrapping to preserve exact vertex positions
                # xatlas duplicates vertices at seams, which changes vertex positions
                # Instead, generate simple planar UVs that don't modify geometry
                print(f"📐 '{label_name}': Generating simple UVs (no vertex duplication)")
                uvs = generate_simple_uvs(mesh)
                mesh_uv = mesh  # Use original mesh, no vertex duplication
                
                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                
                # Save mesh (vertices already in world space, no affine transform needed)
                save_obj_with_uvs_only(mesh_uv, uvs, out_obj, affine=None)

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