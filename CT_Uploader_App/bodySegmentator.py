#!/usr/bin/env python3
# -*- coding: utf-8 -*-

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

# Optional libs
try:
    import xatlas
    XATLAS_OK = True
except Exception:
    XATLAS_OK = False

try:
    from trimesh.smoothing import filter_taubin
    TAUBIN_OK = True
except Exception:
    TAUBIN_OK = False

# ===============================
# Config (speed vs quality)
# ===============================
SMOOTH_SIGMA   = 1.0
MARCHING_STEP  = 2
GEOM_TAUBIN_ITERS = 3   # light smoothing on actual geometry before unwrap (option b)

# Use proxy smoothing ONLY for UV unwrap proxy (does NOT move real verts)
UV_PROXY_TAUBIN_ITERS = 6     # enable proxy smoothing to reduce UV micro-islands
UV_PROXY_TAUBIN_LAMB  = 0.5
UV_PROXY_TAUBIN_NU    = -0.53
UV_PROXY_NORMALIZE    = False # disable proxy normalization to keep straight UV lines

# ===============================
# 3D Texture Export Config
# ===============================
EXPORT_VOLUME_3DTEX = True
VOLUME_HU_MIN       = -1000
VOLUME_HU_MAX       =  2000
VOLUME_MAX_DIM      = 320
VOLUME_FORMAT_R8    = True   # True=R8, False=RHalf

# ===============================
# TotalSegmentator wrapper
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
    Minimal == True:
      - Only remove degenerate faces
      - Keep vertex ordering and indices
      - Do not weld/remove unreferenced vertices
    """
    if minimal:
        mesh.remove_degenerate_faces()
        repair.fix_normals(mesh)
        return mesh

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
# Helpers to build a PROXY mesh for UVs only (no effect on saved verts)
# ===============================
def _make_uv_proxy(mesh_voxel_zyx: trimesh.Trimesh) -> trimesh.Trimesh:
    """
    Create a proxy mesh strictly for xatlas to compute nicer charts:
    - (optional) Taubin smooth
    - (optional) normalize to unit cube
    NOTE: Faces/indices remain identical; only vertex positions are modified.
    """
    proxy = mesh_voxel_zyx.copy()

    # Optional smoothing to improve unwrap without changing final saved verts
    if TAUBIN_OK and UV_PROXY_TAUBIN_ITERS > 0:
        try:
            filter_taubin(proxy, lamb=UV_PROXY_TAUBIN_LAMB, nu=UV_PROXY_TAUBIN_NU, iterations=int(UV_PROXY_TAUBIN_ITERS))
        except Exception as e:
            print(f"⚠️ UV proxy Taubin smoothing skipped: {e}")

    # Optional normalization to unit cube (helps xatlas pack/segment charts)
    if UV_PROXY_NORMALIZE and len(proxy.vertices) > 0:
        v = proxy.vertices
        vmin = v.min(axis=0)
        vmax = v.max(axis=0)
        diag = np.maximum(vmax - vmin, 1e-8)
        # center + scale to ~[0,1]
        v = (v - vmin) / diag
        proxy.vertices = v

    proxy = clean_and_orient(proxy, minimal=True)
    return proxy

# ===============================
# UV unwrap (xatlas) in VOXEL space using PROXY,
# but expand with ORIGINAL verts (so positions stay exact)
# ===============================
def unwrap_with_xatlas_voxel_preserve_positions(mesh_voxel_zyx: trimesh.Trimesh):
    """
    1) Build a PROXY (optionally smoothed & normalized) for nicer UV charts.
    2) Run xatlas on the proxy to get (vmapping, new_indices, uvs).
    3) Build expanded mesh using ORIGINAL verts via vmapping → exact positions.
    """
    if not XATLAS_OK or len(mesh_voxel_zyx.vertices) == 0 or len(mesh_voxel_zyx.faces) == 0:
        raise RuntimeError("xatlas unavailable or mesh empty")

    # Build a smoothed proxy for unwrap to reduce tiny UV islands (positions only).
    proxy = _make_uv_proxy(mesh_voxel_zyx)

    # Run xatlas on the proxy (faces/indices identical), then expand with ORIGINAL verts.
    vmapping, new_indices, uvs = xatlas.parametrize(
        proxy.vertices.astype(np.float32),
        proxy.faces.astype(np.int32)
    )

    # Expand with ORIGINAL (unsmoothed, unnormalized) vertices
    expanded_vertices = mesh_voxel_zyx.vertices[vmapping]
    mesh_expanded_voxel = trimesh.Trimesh(
        vertices=expanded_vertices,
        faces=new_indices,
        process=False
    )
    repair.fix_normals(mesh_expanded_voxel)

    # Normalize UVs to [0,1]
    uv_min = uvs.min(axis=0)
    uv_max = uvs.max(axis=0)
    uv_rng = np.maximum(uv_max - uv_min, 1e-8)
    uvs = ((uvs - uv_min) / uv_rng).astype(np.float32)

    return mesh_expanded_voxel, uvs

# ===============================
# Simple planar UV fallback (no vertex dup; indices still 1:1)
# ===============================
def generate_simple_uvs(mesh: trimesh.Trimesh):
    if len(mesh.vertices) == 0:
        return np.zeros((0, 2), dtype=np.float32)
    uvs = mesh.vertices[:, :2].astype(np.float32)
    uv_min = uvs.min(axis=0)
    uv_max = uvs.max(axis=0)
    uv_rng = np.maximum(uv_max - uv_min, 1e-8)
    uvs = (uvs - uv_min) / uv_rng
    return uvs

# ===============================
# OBJ writer (applies affine; robust winding using orientation sign)
# ===============================
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine, pre_transform_orientation=1):
    """
    Expects mesh.vertices currently in (X,Y,Z) voxel index order *before* affine.
    pre_transform_orientation:
        +1 if no handedness change before this call,
        -1 if you did an odd permutation (e.g., zyx->xyz axis swap).
    Applies affine -> world. Writes 1:1 v/vt indices. Flips winding if needed.
    """
    # Decide once whether we must flip winding due to combined transforms
    total_det_sign = pre_transform_orientation
    if affine is not None:
        try:
            A = np.asarray(affine, dtype=np.float32)[:3, :3]
            detA = np.linalg.det(A)
            total_det_sign *= -1 if detA < 0 else 1
        except Exception:
            pass

    # Apply affine to vertex positions
    if affine is not None:
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)

    # Flip winding if overall orientation is negative
    if total_det_sign < 0:
        mesh.faces = mesh.faces[:, [0, 2, 1]]

    # Minimal cleaning to preserve indices/order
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
# 3D texture helpers
# ===============================
def _compute_stride_for_max_dim(shape_zyx, max_dim):
    if max_dim is None:
        return (1, 1, 1)
    z, y, x = shape_zyx
    sx = max(1, int(np.ceil(x / max_dim)))
    sy = max(1, int(np.ceil(y / max_dim)))
    sz = max(1, int(np.ceil(z / max_dim)))
    return (sz, sy, sx)

def _compute_ct_bounds_from_affine(shape_xyz, affine_4x4, stride_xyz=(1,1,1)):
    X, Y, Z = shape_xyz
    sx, sy, sz = stride_xyz
    S = np.eye(4, dtype=np.float64); S[0,0]=sx; S[1,1]=sy; S[2,2]=sz
    A = affine_4x4 @ S
    corners_ijk = np.array([[0,0,0],[X-1,0,0],[0,Y-1,0],[0,0,Z-1],
                            [X-1,Y-1,0],[X-1,0,Z-1],[0,Y-1,Z-1],[X-1,Y-1,Z-1]], dtype=np.float64)
    corners_h = np.c_[corners_ijk, np.ones((8, 1), dtype=np.float64)]
    corners_xyz = (A @ corners_h.T).T[:, :3]
    return corners_xyz.min(0).astype(float), corners_xyz.max(0).astype(float)

# ===============================
# Volume → Texture3D raw export (aligned bounds)
# ===============================
def export_volume_3dtex(ct_path, output_dir,
                        hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
                        max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
                        affine_override=None, segmentation_shape=None):
    print("🧊 Loading CT for 3D texture export:", ct_path)
    img = nib.load(ct_path)
    vol = img.get_fdata(dtype=np.float32)  # (Z,Y,X)
    spacing_zyx = img.header.get_zooms()[:3]

    print(f"📐 CT image shape (Z,Y,X): {vol.shape}")
    print(f"📐 CT image native affine:\n{img.affine}")

    base_affine = img.affine if affine_override is None else affine_override
    if affine_override is not None:
        print("📐 Using affine_override (from segmentation task)")
        print(f"📐 Affine matrix:\n{base_affine}")
        if not np.allclose(img.affine, affine_override, atol=1e-6):
            print("⚠️  WARNING: CT image affine differs from segmentation affine!")
    else:
        print("📐 Using CT image's native affine")
        print(f"📐 Affine matrix:\n{base_affine}")

    Z0_orig, Y0_orig, X0_orig = vol.shape
    print(f"📐 Original CT volume shape (Z,Y,X): ({Z0_orig}, {Y0_orig}, {X0_orig})")

    sz, sy, sx = _compute_stride_for_max_dim((Z0_orig, Y0_orig, X0_orig), max_dim)
    if (sz, sy, sx) != (1, 1, 1):
        print(f"🔻 Downsampling by stride (z,y,x)=({sz},{sy},{sx})")
        vol = vol[::sz, ::sy, ::sx]
        spacing_zyx = (spacing_zyx[0]*sz, spacing_zyx[1]*sy, spacing_zyx[2]*sx)

    print(f"🎚️ Normalizing HU to [0,1] using window: [{hu_min}, {hu_max}]")
    vol = np.clip((vol - hu_min) / (hu_max - hu_min), 0.0, 1.0)

    Z, Y, X = vol.shape
    shape_xyz = (X, Y, Z)
    spacing_xyz = (spacing_zyx[2], spacing_zyx[1], spacing_zyx[0])

    if segmentation_shape is not None:
        segZ, segY, segX = segmentation_shape
        shape_for_bounds = (segX, segY, segZ)
        print(f"📐 Using SEGMENTATION dimensions for CT bounds: ({segX}x{segY}x{segZ})")
        if (segX, segY, segZ) != (X0_orig, Y0_orig, Z0_orig):
            print("⚠️  WARNING: Segmentation dims differ from CT volume dims!")
    else:
        shape_for_bounds = (X0_orig, Y0_orig, Z0_orig)
        print(f"📐 Using CT volume dimensions for CT bounds: ({X0_orig}x{Y0_orig}x{Z0_orig})")

    ct_min, ct_max = _compute_ct_bounds_from_affine(
        shape_xyz=shape_for_bounds, affine_4x4=base_affine, stride_xyz=(1,1,1)
    )
    print(f"📐 CT Bounds: min=({ct_min[0]:.2f}, {ct_min[1]:.2f}, {ct_min[2]:.2f}), "
          f"max=({ct_max[0]:.2f}, {ct_max[1]:.2f}, {ct_max[2]:.2f})")
    print(f"📐 Volume shape (X,Y,Z): {shape_xyz}; Downsampling stride: (sx={sx}, sy={sy}, sz={sz})")

    raw_path  = os.path.join(output_dir, "ct_volume.bytes")
    meta_path = os.path.join(output_dir, "ct_volume.json")

    if use_r8:
        (vol * 255.0 + 0.5).astype(np.uint8).tofile(raw_path)
        dtype_str = "R8"
    else:
        vol.astype(np.float16).tofile(raw_path)
        dtype_str = "RHalf"

    meta = {
        "shape":   [int(shape_xyz[0]), int(shape_xyz[1]), int(shape_xyz[2])],
        "order":   "ZYX",
        "spacing": [float(spacing_xyz[0]), float(spacing_xyz[1]), float(spacing_xyz[2])],
        "hu_min":  float(hu_min),
        "hu_max":  float(hu_max),
        "dtype":   dtype_str,
        "ct_bounds": {"min": list(map(float, ct_min)), "max": list(map(float, ct_max))},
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
# ===============================
def main(ct_path, output_dir, segmentation_task="heart"):
    os.makedirs(output_dir, exist_ok=True)

    # --- Establish the golden affine once ---
    first_task = "heartchambers_highres" if segmentation_task in ("heart", "total") else segmentation_task.split(",")[0].strip()
    print(f"--- Running first task '{first_task}' to establish coordinate system ---")
    seg_data_for_affine, affine_for_save = run_totalsegmentator(ct_path, task=first_task, fast=False)
    print(f"--- Using affine from '{first_task}' for all exported files ---")
    print(f"📐 Segmentation data shape: {seg_data_for_affine.shape}")
    print(f"📐 Segmentation affine:\n{affine_for_save}")

    # --- Export the 3D volume texture once, aligned with the same affine ---
    if EXPORT_VOLUME_3DTEX:
        export_volume_3dtex(
            ct_path, output_dir,
            hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
            affine_override=affine_for_save, segmentation_shape=seg_data_for_affine.shape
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
    seeded = {first_task}  # We've already run this task

    def process_task(task, seg_data, affine):
        cmap = class_map.get(task, {})
        print(f"🧩 Using {len(cmap)} labels for task '{task}'")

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

                # marching_cubes returns coords in ARRAY AXIS ORDER (z,y,x) for (Z,Y,X) volumes
                verts_zyx, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5,
                    spacing=(1.0, 1.0, 1.0),
                    step_size=MARCHING_STEP, allow_degenerate=False
                )
                mesh_voxel_zyx = trimesh.Trimesh(vertices=verts_zyx, faces=faces, process=False)

                # Minimal clean BEFORE unwrap (no welding; preserve indices)
                mesh_voxel_zyx = clean_and_orient(mesh_voxel_zyx, minimal=True)

                # ✨ Option (b): Lightly smooth the ACTUAL geometry before unwrap
                if TAUBIN_OK and GEOM_TAUBIN_ITERS > 0:
                    try:
                        vmin0 = mesh_voxel_zyx.vertices.min(axis=0) if len(mesh_voxel_zyx.vertices) else None
                        vmax0 = mesh_voxel_zyx.vertices.max(axis=0) if len(mesh_voxel_zyx.vertices) else None
                        filter_taubin(mesh_voxel_zyx, lamb=0.5, nu=-0.53, iterations=int(GEOM_TAUBIN_ITERS))
                        if vmin0 is not None and vmax0 is not None:
                            vmin1 = mesh_voxel_zyx.vertices.min(axis=0)
                            vmax1 = mesh_voxel_zyx.vertices.max(axis=0)
                            print(f"🎛️  Taubin (iters={GEOM_TAUBIN_ITERS}) AABB before→after: "
                                  f"[{vmin0[0]:.1f},{vmin0[1]:.1f},{vmin0[2]:.1f}]→[{vmin1[0]:.1f},{vmin1[1]:.1f},{vmin1[2]:.1f}], "
                                  f"[{vmax0[0]:.1f},{vmax0[1]:.1f},{vmax0[2]:.1f}]→[{vmax1[0]:.1f},{vmax1[1]:.1f},{vmax1[2]:.1f}]")
                    except Exception as e:
                        print(f"⚠️ Geom Taubin smoothing skipped: {e}")

                # ✅ Unwrap directly on the smoothed geometry (voxel space)
                try:
                    vmapping, new_indices, uvs = xatlas.parametrize(
                        mesh_voxel_zyx.vertices.astype(np.float32),
                        mesh_voxel_zyx.faces.astype(np.int32)
                    )
                    mesh_uv_voxel_zyx = trimesh.Trimesh(
                        vertices=mesh_voxel_zyx.vertices[vmapping],
                        faces=new_indices,
                        process=False
                    )
                    repair.fix_normals(mesh_uv_voxel_zyx)
                    # Normalize UVs to [0,1]
                    uv_min = uvs.min(axis=0)
                    uv_max = uvs.max(axis=0)
                    uv_rng = np.maximum(uv_max - uv_min, 1e-8)
                    uvs = ((uvs - uv_min) / uv_rng).astype(np.float32)
                    print(f"📐 '{label_name}': xatlas UVs generated on smoothed geometry (direct; seams duplicated)")
                except Exception as e:
                    print(f"⚠️ xatlas failed ({e}); falling back to simple planar UVs")
                    mesh_uv_voxel_zyx = mesh_voxel_zyx
                    uvs = generate_simple_uvs(mesh_uv_voxel_zyx)

                # ⛳️ Swap (z,y,x) → (x,y,z) AFTER unwrap so affine sees (X,Y,Z)
                # This is an ODD permutation → pre_transform_orientation = -1
                if len(mesh_uv_voxel_zyx.vertices) > 0:
                    v = mesh_uv_voxel_zyx.vertices
                    mesh_uv_voxel_zyx.vertices = np.column_stack([v[:, 2], v[:, 1], v[:, 0]])

                # 🔎 Verification: compute world-space bounds (without mutating the mesh)
                try:
                    if len(mesh_uv_voxel_zyx.vertices) > 0:
                        v_local = mesh_uv_voxel_zyx.vertices.astype(np.float32)
                        v_local_h = np.c_[v_local, np.ones((len(v_local), 1), dtype=np.float32)]
                        v_world = (affine @ v_local_h.T).T[:, :3]
                        vmin_w = v_world.min(axis=0)
                        vmax_w = v_world.max(axis=0)
                        vcenter_w = v_world.mean(axis=0)
                        print(f"📐 '{label_name}' world-space bounds: "
                              f"min=({vmin_w[0]:.2f},{vmin_w[1]:.2f},{vmin_w[2]:.2f}), "
                              f"max=({vmax_w[0]:.2f},{vmax_w[1]:.2f},{vmax_w[2]:.2f}), "
                              f"center=({vcenter_w[0]:.2f},{vcenter_w[1]:.2f},{vcenter_w[2]:.2f})")
                    print(f"🎛️  UVs count: {len(uvs)} ; verts (expanded) count: {len(mesh_uv_voxel_zyx.vertices)}")
                except Exception as e:
                    print(f"⚠️ Verification logging failed: {e}")

                out_obj = os.path.join(output_dir, f"{label_name}.obj")

                # Apply affine in writer; pass orientation flag for robust winding
                save_obj_with_uvs_only(
                    mesh_uv_voxel_zyx, uvs, out_obj,
                    affine=affine, pre_transform_orientation=-1
                )

                processed_names.add(lname)

            except Exception as e:
                print(f"❌ Failed to mesh {label_name}: {e}")

    # Process first (seed) task with its already-loaded data
    print(f"--- Processing task '{first_task}' (from initial run) ---")
    process_task(first_task, seg_data_for_affine, affine_for_save)

    # Process remaining tasks (reuse golden affine)
    for task in tasks_to_run:
        if task in seeded:
            continue
        print(f"--- Running task '{task}' ---")
        seg_data, _ = run_totalsegmentator(ct_path, task=task, fast=False)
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
