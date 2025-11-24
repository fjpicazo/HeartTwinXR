#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Body Segmentator: convert CT scans into segmented meshes + UVs and a 3D volume texture.
"""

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

# Check for optional libraries used for higher quality meshes/UVs.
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
# Configuration
# ===============================
SMOOTH_SIGMA = 1.0          # Controls how much we blur the binary mask before marching cubes.
MARCHING_STEP = 2           # Larger step -> fewer triangles, faster processing, less detail.
GEOM_TAUBIN_ITERS = 3       # Number of smoothing iterations; 0 disables Taubin smoothing.

# 3D Texture Export Settings
EXPORT_VOLUME_3DTEX = True   # Enables CT volume export as a 3D texture.
VOLUME_HU_MIN = -1000        # Lower HU bound for windowing (air).
VOLUME_HU_MAX = 2000         # Upper HU bound for windowing (dense bone).
VOLUME_MAX_DIM = 320         # Clamp largest dimension to keep texture size reasonable.
VOLUME_FORMAT_R8 = True      # If False, use 16-bit float (larger file, more precision).

# When running "total" + heartchambers_highres, these labels are better sourced
# from the heartchambers_highres task and should be excluded from "total".
EXCLUDED_LABELS_FROM_TOTAL = ["heart", "aorta", "pulmonary_artery"]

# ===============================
# TotalSegmentator Wrapper
# ===============================

# Run TotalSegmentator and return label volume + affine.
def run_totalsegmentator(ct_path, task="heartchambers_highres", fast=False):
    """Run TotalSegmentator task and return (seg_data, affine)."""
    print(f"🟢 Running TotalSegmentator task: {task}")
    # Using output=None returns a nibabel image instead of writing to disk.
    seg_img = totalsegmentator(ct_path, output=None, task=task, fast=fast)
    seg_data = seg_img.get_fdata()

    # Basic segmentation stats are useful when debugging bad scans or tasks.
    unique_labels = np.unique(seg_data)
    non_zero_voxels = np.count_nonzero(seg_data)
    total_voxels = seg_data.size
    non_zero_percent = (non_zero_voxels / total_voxels * 100) if total_voxels > 0 else 0.0

    print(f"✅ Segmentation done ({task})")
    print(f"📊 Segmentation Quality:")
    print(f"   Shape: {seg_data.shape}, dtype: {seg_data.dtype}")
    print(f"   Unique labels: {len(unique_labels)} (IDs: {unique_labels[:10]}{'...' if len(unique_labels) > 10 else ''})")
    print(f"   Non-zero voxels: {non_zero_voxels:,} / {total_voxels:,} ({non_zero_percent:.2f}%)")

    return seg_data, seg_img.affine

# ===============================
# Mesh Utilities
# ===============================

# Basic mesh cleanup and orientation fix.
def clean_and_orient(mesh: trimesh.Trimesh, minimal=True) -> trimesh.Trimesh:
    """Remove degenerate faces and fix normals; optionally do extra cleanup."""
    # Remove faces with zero area or other degeneracies that can confuse downstream tools.
    mesh.remove_degenerate_faces()
    # Ensure normals are consistent; avoids shading artifacts in Unity.
    repair.fix_normals(mesh)
    if not minimal:
        # Extra cleanup is useful offline but might be too aggressive for some pipelines.
        mesh.remove_duplicate_faces()
        mesh.remove_unreferenced_vertices()
        # Volume sign indicates orientation; flip if inverted.
        try:
            if mesh.volume < 0:
                mesh.invert()
        except Exception:
            # Some meshes may not have a well-defined volume.
            pass
    return mesh

# Planar UVs as a robust fallback when xatlas is unavailable.
def generate_simple_uvs(mesh: trimesh.Trimesh):
    """Generate simple planar UVs from vertex XY coordinates."""
    if len(mesh.vertices) == 0:
        # Empty mesh, no UVs to compute.
        return np.zeros((0, 2), dtype=np.float32)

    # Use XY as UV basis; works “well enough” for simple visualizations.
    uvs = mesh.vertices[:, :2].astype(np.float32)
    uv_min = uvs.min(axis=0)
    uv_max = uvs.max(axis=0)
    # Avoid division by zero in degenerate extents.
    uv_rng = np.maximum(uv_max - uv_min, 1e-8)
    uvs = (uvs - uv_min) / uv_rng
    return uvs

# Prefer xatlas UVs; otherwise fallback to planar UV mapping.
def generate_uv_coordinates(mesh: trimesh.Trimesh):
    """Return (mesh_with_possible_vertex_expansion, uvs)."""
    # If xatlas is missing or the mesh is degenerate, use planar UVs.
    if not XATLAS_OK or len(mesh.vertices) == 0 or len(mesh.faces) == 0:
        return mesh, generate_simple_uvs(mesh)

    try:
        # xatlas unwraps UVs and may create new vertices at UV seams.
        vmapping, new_indices, uvs = xatlas.parametrize(
            mesh.vertices.astype(np.float32),
            mesh.faces.astype(np.int32)
        )

        # We must build a new mesh using the remapped vertices, or UV seams won't line up.
        mesh_expanded = trimesh.Trimesh(
            vertices=mesh.vertices[vmapping],
            faces=new_indices,
            process=False
        )
        repair.fix_normals(mesh_expanded)

        # Normalize to [0,1] to avoid overly large or negative UV ranges.
        uv_min = uvs.min(axis=0)
        uv_max = uvs.max(axis=0)
        uv_rng = np.maximum(uv_max - uv_min, 1e-8)
        uvs = ((uvs - uv_min) / uv_rng).astype(np.float32)
        return mesh_expanded, uvs
    except Exception as e:
        # If unwrapping fails for any reason, we still want a usable mesh.
        print(f"⚠️ xatlas failed ({e}); falling back to simple planar UVs")
        return mesh, generate_simple_uvs(mesh)

# ===============================
# OBJ File Writer
# ===============================

# Apply affine / X-flip, fix winding, and export mesh + UVs as OBJ.
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine,
                           pre_transform_orientation=1, apply_unity_x_flip=False):
    """Save mesh with UVs to OBJ, applying world transform and optional X flip."""
    total_det_sign = pre_transform_orientation
    if affine is not None:
        try:
            # Only the rotation/scale part determines handedness.
            A = np.asarray(affine, dtype=np.float32)[:3, :3]
            detA = np.linalg.det(A)
            # Negative determinant = orientation flip (right-handed -> left-handed).
            total_det_sign *= -1 if detA < 0 else 1
        except Exception:
            # If this fails, fall back to assuming orientation is unchanged.
            pass

    if affine is not None:
        # Convert voxel indices (i,j,k) into world coordinates (x,y,z).
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)

    if apply_unity_x_flip:
        # Unity flips X internally when importing OBJ; we pre-flip here so
        # that meshes align with the CT volume used for 3D textures.
        mesh.vertices[:, 0] = -mesh.vertices[:, 0]
        total_det_sign *= -1

    if total_det_sign < 0:
        # If our combined transforms flipped orientation, fix winding to keep
        # normals pointing outward.
        mesh.faces = mesh.faces[:, [0, 2, 1]]

    # Final cleanup pass before writing to disk.
    mesh = clean_and_orient(mesh, minimal=True)

    with open(output_path, "w") as f:
        # Positions
        for v in mesh.vertices:
            f.write(f"v {v[0]} {v[1]} {v[2]}\n")
        # UVs
        for uv in uvs:
            f.write(f"vt {uv[0]} {uv[1]}\n")
        # Faces reference position index and matching UV index.
        for face in (mesh.faces + 1):
            f.write(f"f {face[0]}/{face[0]} {face[1]}/{face[1]} {face[2]}/{face[2]}\n")

    print(f"💾 Saved OBJ: {output_path}")

# ===============================
# 3D Texture Export Helpers
# ===============================

# Compute strides to keep volume within a maximum dimension.
def _compute_stride_for_max_dim(shape_ijk, max_dim):
    """Return (s0, s1, s2) strides such that max dimension <= max_dim."""
    if max_dim is None:
        # No downsampling requested.
        return (1, 1, 1)

    dim0, dim1, dim2 = shape_ijk
    # Stride ensures each dimension shrinks to <= max_dim.
    s0 = max(1, int(np.ceil(dim0 / max_dim)))
    s1 = max(1, int(np.ceil(dim1 / max_dim)))
    s2 = max(1, int(np.ceil(dim2 / max_dim)))
    return (s0, s1, s2)

# Use CT affine to compute world-space bounds of the volume.
def _compute_ct_bounds_from_affine(shape_ijk, affine_4x4, stride_ijk=(1, 1, 1)):
    """Return (min_xyz, max_xyz) for the volume in world space."""
    D0, D1, D2 = shape_ijk
    s0, s1, s2 = stride_ijk

    # Stride scaling is applied to the index space so bounds remain correct for
    # downsampled volumes.
    S = np.eye(4, dtype=np.float64)
    S[0, 0] = s0
    S[1, 1] = s1
    S[2, 2] = s2
    A = affine_4x4 @ S

    # Define the 8 corners of the volume in index space.
    corners_ijk = np.array([
        [0, 0, 0],
        [D0 - 1, 0, 0],
        [0, D1 - 1, 0],
        [0, 0, D2 - 1],
        [D0 - 1, D1 - 1, 0],
        [D0 - 1, 0, D2 - 1],
        [0, D1 - 1, D2 - 1],
        [D0 - 1, D1 - 1, D2 - 1]
    ], dtype=np.float64)

    # Transform all corners to world space.
    corners_h = np.c_[corners_ijk, np.ones((8, 1), dtype=np.float64)]
    corners_xyz = (A @ corners_h.T).T[:, :3]
    return corners_xyz.min(0).astype(float), corners_xyz.max(0).astype(float)

# Export CT as a Unity-friendly 3D texture + JSON metadata.
def export_volume_3dtex(ct_path, output_dir,
                        hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
                        max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
                        affine_override=None, segmentation_shape=None):
    """Export CT volume as 3D texture bytes plus metadata JSON."""
    print("🧊 Loading CT for 3D texture export:", ct_path)
    img = nib.load(ct_path)
    # We explicitly request float32 to keep memory usage predictable.
    vol = img.get_fdata(dtype=np.float32)
    # Voxel spacing along each index axis.
    spacing_ijk = img.header.get_zooms()[:3]

    # Always use the CT affine for bounds; this is the ground truth geometry.
    ct_affine = img.affine

    if affine_override is not None:
        # Compare CT affine vs segmentation affine; they should usually match.
        affine_diff = np.abs(img.affine - affine_override)
        max_diff = np.max(affine_diff)
        mean_diff = np.mean(affine_diff)

        if max_diff > 1e-3:
            print("⚠️  WARNING: CT image affine differs from segmentation affine!")
            print(f"   Max difference: {max_diff:.6f}, Mean difference: {mean_diff:.6f}")
            print(f"   CT affine:\n{img.affine}")
            print(f"   Segmentation affine:\n{affine_override}")
            print(f"   📌 Using CT's own affine for bounds calculation (correct for material alignment)")
        else:
            print(f"✅ CT and segmentation affines match (max diff: {max_diff:.6f})")

    D0_orig, D1_orig, D2_orig = vol.shape
    # We interpret dim0, dim1, dim2 as X, Y, Z for Unity mapping purposes.
    print(f"📐 CT volume shape (dim0, dim1, dim2) - (X, Y, Z): ({D0_orig}, {D1_orig}, {D2_orig})")

    if segmentation_shape is not None:
        # If shapes don't match, we still proceed, but it’s a red flag for alignment.
        if segmentation_shape != (D0_orig, D1_orig, D2_orig):
            print(f"⚠️  WARNING: CT volume shape differs from segmentation shape!")
            print(f"   CT shape: ({D0_orig}, {D1_orig}, {D2_orig})")
            print(f"   Segmentation shape: {segmentation_shape}")
            print(f"   📌 Using CT's own shape for bounds calculation (correct for material alignment)")
        else:
            print(f"✅ CT and segmentation shapes match")

    # Determine downsampling strides given a maximum dimension.
    s0, s1, s2 = _compute_stride_for_max_dim((D0_orig, D1_orig, D2_orig), max_dim)
    if (s0, s1, s2) != (1, 1, 1):
        print(f"🔻 Downsampling by stride (sX,sY,sZ)=({s0},{s1},{s2})")
        # Strided slicing efficiently shrinks the volume.
        vol = vol[::s0, ::s1, ::s2]
        # Adjust spacing so distances in mm remain correct.
        spacing_ijk = (spacing_ijk[0] * s0, spacing_ijk[1] * s1, spacing_ijk[2] * s2)

    # Apply HU windowing and normalize to [0, 1] so we can store intensities in R8/RHalf.
    print(f"🎚️ Normalizing HU to [0,1] using window: [{hu_min}, {hu_max}]")
    vol = np.clip((vol - hu_min) / (hu_max - hu_min), 0.0, 1.0)

    # Unity's Texture3D expects the data buffer with Z varying fastest (Z-major).
    # Numpy volumes are stored in (X,Y,Z) index order, so we transpose to (Z,Y,X).
    print(f"🔄 Transposing 3D texture from (X,Y,Z) to (Z,Y,X) for Unity's Z-major byte order")
    vol_for_unity_ZYX = vol.transpose(2, 1, 0)

    shape_for_json = vol.shape  # Still (X,Y,Z) for logical shape.
    spacing_for_json = spacing_ijk

    print(f"📐 Final texture shape (X,Y,Z) in JSON: ({shape_for_json[0]}, {shape_for_json[1]}, {shape_for_json[2]})")

    # For bounds, we use original CT shape so ct_bounds reflect the full scan coverage.
    shape_for_bounds = (D0_orig, D1_orig, D2_orig)

    print(f"📐 Computing CT bounds using CT's own affine and shape: {shape_for_bounds}")
    ct_min, ct_max = _compute_ct_bounds_from_affine(
        shape_ijk=shape_for_bounds, affine_4x4=ct_affine, stride_ijk=(1, 1, 1)
    )
    print(
        f"📐 CT Bounds: min=({ct_min[0]:.2f}, {ct_min[1]:.2f}, {ct_min[2]:.2f}), "
        f"max=({ct_max[0]:.2f}, {ct_max[1]:.2f}, {ct_max[2]:.2f})"
    )

    raw_path = os.path.join(output_dir, "ct_volume.bytes")
    meta_path = os.path.join(output_dir, "ct_volume.json")

    if use_r8:
        # Pack normalized [0,1] intensity into 0–255 byte range.
        (vol_for_unity_ZYX * 255.0 + 0.5).astype(np.uint8).tofile(raw_path)
        dtype_str = "R8"
    else:
        # Use half-precision floats when more dynamic range is needed.
        vol_for_unity_ZYX.astype(np.float16).tofile(raw_path)
        dtype_str = "RHalf"

    # JSON metadata drives the Unity loader: shape, spacing, HU window, bounds, etc.
    meta = {
        "shape": [int(shape_for_json[0]), int(shape_for_json[1]), int(shape_for_json[2])],
        "order": "XYZ_Shape_ZYX_Bytes",  # Make the mismatch explicit for anyone reading this.
        "spacing": [float(spacing_for_json[0]), float(spacing_for_json[1]), float(spacing_for_json[2])],
        "hu_min": float(hu_min),
        "hu_max": float(hu_max),
        "dtype": dtype_str,
        "ct_bounds": {"min": list(map(float, ct_min)), "max": list(map(float, ct_max))},
        "note": "Bytes are in (Z,Y,X) order for Unity. Shape is (X,Y,Z)."
    }
    with open(meta_path, "w") as f:
        json.dump(meta, f, indent=2)

    vox_count = int(shape_for_json[0] * shape_for_json[1] * shape_for_json[2])
    bpp = 1 if use_r8 else 2
    size_mb = vox_count * bpp / (1024 * 1024)
    print(f"💾 Wrote 3D texture: {raw_path} ({size_mb:.1f} MB), meta: {meta_path}")

# ===============================
# Main Processing Function
# ===============================

# Entry point: run segmentation task(s), generate meshes, and export results.
def main(ct_path, output_dir, segmentation_task="heart", needs_unity_x_flip=False):
    """Run segmentation + meshing pipeline for a single CT scan."""
    os.makedirs(output_dir, exist_ok=True)

    # Decide which task to run first; this gives us an affine and base labels.
    if segmentation_task.lower() in ("heart", "total"):
        first_task = "heartchambers_highres" if segmentation_task.lower() == "heart" else "total"
    else:
        # For a custom string "taskA,taskB", we seed with the first task.
        first_task = segmentation_task.split(",")[0].strip()

    print(f"--- Running first task '{first_task}' to establish coordinate system ---")
    seg_data_for_affine, affine_for_save = run_totalsegmentator(ct_path, task=first_task, fast=False)
    print(f"📐 Segmentation data shape: {seg_data_for_affine.shape}")
    print(f"📐 Affine matrix shape: {affine_for_save.shape}")
    print(f"📐 Affine matrix:\n{affine_for_save}")

    # Use the CT's affine for meshes so they share a frame of reference with the CT volume.
    ct_img = nib.load(ct_path)
    ct_affine_for_meshes = ct_img.affine

    # Affine mismatch indicates potential registration issues between CT and segmentation.
    affine_diff = np.abs(ct_affine_for_meshes - affine_for_save)
    max_diff = np.max(affine_diff)
    if max_diff > 1e-3:
        print(f"⚠️  WARNING: CT and segmentation affines differ (max diff: {max_diff:.6f})")
        print(f"   Using CT's affine for both bounds and mesh transformation to ensure alignment")
        print(f"   CT affine:\n{ct_affine_for_meshes}")
        print(f"   Segmentation affine:\n{affine_for_save}")
    else:
        print(f"✅ CT and segmentation affines match (max diff: {max_diff:.6f})")
        print(f"   Using CT's affine for consistency")

    if needs_unity_x_flip:
        # This flag is used when Unity's OBJ import orientation needs to be compensated for.
        print(f"🔄 Unity X-axis flip will be applied to meshes for coordinate system compatibility")

    if EXPORT_VOLUME_3DTEX:
        # Export CT volume once; all meshes will be aligned against this dataset.
        export_volume_3dtex(
            ct_path, output_dir,
            hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
            affine_override=affine_for_save, segmentation_shape=seg_data_for_affine.shape
        )

    # Build the list of tasks to run.
    task_str = str(segmentation_task).strip().lower()
    if task_str == "heart":
        tasks_to_run = ["heartchambers_highres"]
    elif task_str == "total":
        # "total" (body) + "heartchambers_highres" (better heart detail).
        tasks_to_run = ["total", "heartchambers_highres"]
    else:
        # Allow arbitrary comma-separated task lists.
        tasks_to_run = [t.strip() for t in str(segmentation_task).split(",") if t.strip()]

    processed_names = set()  # Tracks which anatomical names we've already exported.
    seeded = {first_task}    # Ensures we don't re-run the initial task.

    # Inner helper to process a single task into OBJ meshes.
    def process_task(task, seg_data, affine, excluded_labels=None, apply_unity_x_flip=False):
        """Convert a label volume for a given task into OBJ meshes."""
        cmap = class_map.get(task, {})
        print(f"🧩 Processing task '{task}' with {len(cmap)} labels")

        excluded_lower = [label.lower() for label in (excluded_labels or [])]

        for label_id in np.unique(seg_data):
            if int(label_id) == 0:
                # Label 0 = background, always skip.
                continue

            # Map label ID -> human-readable name via class_map.
            label_name = cmap.get(int(label_id), None)
            if not label_name:
                # Some class_maps use reversed mapping; handle both patterns.
                for k, v in cmap.items():
                    if v == int(label_id):
                        label_name = k
                        break
            if not label_name:
                # Fallback name when no mapping is known.
                label_name = f"{task}_label_{int(label_id)}"

            lname = label_name.lower()
            if excluded_lower and lname in excluded_lower:
                # Skip low-res versions when a better version exists in another task.
                print(f"⏭️  Skipping excluded label: {label_name}")
                continue

            if lname in processed_names:
                # Avoid exporting identical structures multiple times across tasks.
                continue

            print(f"🔹 Meshing: {label_name}")
            # Binary mask for this label.
            mask = (seg_data == int(label_id))

            mask_voxels = np.count_nonzero(mask)
            mask_percent = (mask_voxels / mask.size * 100) if mask.size > 0 else 0.0
            print(f"   Mask: {mask_voxels:,} voxels ({mask_percent:.4f}% of volume)")

            if not mask.any():
                # Fully empty mask (should not happen often but easy to guard).
                print(f"   ⚠️  Empty mask, skipping")
                continue

            try:
                # Smoothing reduces staircase artifacts from voxelization.
                smoothed = gaussian_filter(mask.astype(np.float32), sigma=SMOOTH_SIGMA)

                # Marching cubes returns vertices in voxel index space (i,j,k).
                verts_ijk, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5,
                    spacing=(1.0, 1.0, 1.0),
                    step_size=MARCHING_STEP, allow_degenerate=False
                )

                print(f"   📐 Marching cubes: {len(verts_ijk):,} vertices, {len(faces):,} faces")

                mesh_voxel_ijk = trimesh.Trimesh(vertices=verts_ijk, faces=faces, process=False)

                mesh_voxel_ijk = clean_and_orient(mesh_voxel_ijk, minimal=True)

                print(f"   🧹 After cleaning: {len(mesh_voxel_ijk.vertices):,} vertices, {len(mesh_voxel_ijk.faces):,} faces")

                try:
                    mesh_volume = mesh_voxel_ijk.volume
                    print(f"   📦 Mesh volume: {mesh_volume:,.2f} voxel³")
                except Exception:
                    mesh_volume = 0.0
                    print(f"   ⚠️  Could not calculate mesh volume")

                if TAUBIN_OK and GEOM_TAUBIN_ITERS > 0:
                    # Taubin smoothing is designed to reduce noise while avoiding shrinkage.
                    try:
                        filter_taubin(mesh_voxel_ijk, lamb=0.5, nu=-0.53, iterations=int(GEOM_TAUBIN_ITERS))
                        print(f"   ✨ Applied Taubin smoothing ({GEOM_TAUBIN_ITERS} iterations)")
                    except Exception as e:
                        print(f"   ⚠️ Geometry smoothing skipped: {e}")

                # Generate UVs in voxel index space; transform to world space later.
                mesh_uv_voxel_ijk, uvs = generate_uv_coordinates(mesh_voxel_ijk)

                print(f"   🎨 UV coordinates: {len(uvs):,} UVs generated")

                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                save_obj_with_uvs_only(
                    mesh_uv_voxel_ijk, uvs, out_obj,
                    affine=affine,
                    pre_transform_orientation=1,
                    apply_unity_x_flip=apply_unity_x_flip
                )

                final_vertices = len(mesh_uv_voxel_ijk.vertices)
                final_faces = len(mesh_uv_voxel_ijk.faces)
                # Rough completeness metric: how many vertices survived cleaning/smoothing.
                mesh_completeness = (final_vertices / len(verts_ijk) * 100) if len(verts_ijk) > 0 else 0.0

                print(f"   ✅ Saved: {out_obj}")
                print(f"   📊 Final mesh: {final_vertices:,} vertices, {final_faces:,} faces")
                print(f"   📈 Mesh completeness: {mesh_completeness:.2f}% (vertices preserved)")

                if mesh_completeness < 50.0:
                    # Warn if we lost more than half of the mesh; might indicate
                    # overly aggressive cleaning or pathological geometry.
                    print(f"   ⚠️  WARNING: Significant mesh loss detected ({100 - mesh_completeness:.2f}% vertices lost)!")

                processed_names.add(lname)

            except Exception as e:
                # Keep going even if a particular label fails to mesh.
                import traceback
                traceback.print_exc()
                print(f"❌ Failed to mesh {label_name}: {e}")

    print(f"--- Processing task '{first_task}' ---")
    excluded_for_first = EXCLUDED_LABELS_FROM_TOTAL if first_task == "total" else None
    process_task(first_task, seg_data_for_affine, ct_affine_for_meshes,
                 excluded_labels=excluded_for_first, apply_unity_x_flip=needs_unity_x_flip)

    # Run any remaining tasks and merge results.
    for task in tasks_to_run:
        if task in seeded:
            # Already processed as the initial seed task.
            continue
        print(f"--- Running task '{task}' ---")
        seg_data, _ = run_totalsegmentator(ct_path, task=task, fast=False)
        excluded_for_task = EXCLUDED_LABELS_FROM_TOTAL if task == "total" else None
        process_task(task, seg_data, ct_affine_for_meshes,
                     excluded_labels=excluded_for_task, apply_unity_x_flip=needs_unity_x_flip)

    print("=" * 80)
    print("✅ All segmentations processed, OBJ files saved.")
    print(f"📊 Summary:")
    print(f"   Processed {len(processed_names)} unique organ parts")
    print(f"   Output directory: {output_dir}")

    # Quick file listing to confirm output contents.
    obj_files = [f for f in os.listdir(output_dir) if f.endswith('.obj')]
    if obj_files:
        print(f"   Generated {len(obj_files)} OBJ file(s):")
        for obj_file in sorted(obj_files):
            obj_path = os.path.join(output_dir, obj_file)
            file_size = os.path.getsize(obj_path) / (1024 * 1024)
            print(f"      - {obj_file} ({file_size:.2f} MB)")
    else:
        print(f"   ⚠️  No OBJ files found in output directory!")

    print("=" * 80)
    return True

if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes_uv_only"
    # "heart" -> only heartchambers_highres
    # "total" -> EVERYTHING from 'total' + heartchambers_highres
    #            (excludes heart-related labels from 'total' to avoid duplicates)
    main(ct_path, output_dir, segmentation_task="total")
