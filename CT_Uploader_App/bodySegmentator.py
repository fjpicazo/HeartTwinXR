#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Body Segmentator - Converts CT scans to 3D meshes with UV coordinates
Uses TotalSegmentator for segmentation and generates OBJ files with texture coordinates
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

# Check for optional libraries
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
SMOOTH_SIGMA = 1.0          # Gaussian blur for smoother meshes
MARCHING_STEP = 2            # Step size for marching cubes (higher = fewer triangles)
GEOM_TAUBIN_ITERS = 3        # Number of smoothing iterations on mesh geometry

# 3D Texture Export Settings
EXPORT_VOLUME_3DTEX = True   # Whether to export 3D volume texture
VOLUME_HU_MIN = -1000        # Minimum Hounsfield unit for normalization
VOLUME_HU_MAX = 2000         # Maximum Hounsfield unit for normalization
VOLUME_MAX_DIM = 320         # Maximum dimension for downsampling
VOLUME_FORMAT_R8 = True      # True = 8-bit, False = 16-bit float

# Labels to exclude from total segmentation when using highres heart
EXCLUDED_LABELS_FROM_TOTAL = ["heart", "aorta", "pulmonary_artery"]

# ===============================
# TotalSegmentator Wrapper
# ===============================
def run_totalsegmentator(ct_path, task="heartchambers_highres", fast=False):
    """Run TotalSegmentator on CT scan and return segmentation data with affine matrix"""
    print(f"🟢 Running TotalSegmentator task: {task}")
    seg_img = totalsegmentator(ct_path, output=None, task=task, fast=fast)
    print(f"✅ Segmentation done ({task})")
    # Return segmentation data and affine matrix for coordinate transformation
    return seg_img.get_fdata(), seg_img.affine

# ===============================
# Mesh Utilities
# ===============================
def clean_and_orient(mesh: trimesh.Trimesh, minimal=True) -> trimesh.Trimesh:
    """Clean mesh by removing degenerate faces and fixing normals"""
    mesh.remove_degenerate_faces()
    repair.fix_normals(mesh)
    if not minimal:
        # Additional cleaning: remove duplicates and unreferenced vertices
        mesh.remove_duplicate_faces()
        mesh.remove_unreferenced_vertices()
        # Invert if volume is negative
        try:
            if mesh.volume < 0:
                mesh.invert()
        except Exception:
            pass
    return mesh

def generate_simple_uvs(mesh: trimesh.Trimesh):
    """Generate simple planar UV coordinates from vertex X,Y positions"""
    if len(mesh.vertices) == 0:
        return np.zeros((0, 2), dtype=np.float32)
    # Use first two vertex coordinates as UV
    uvs = mesh.vertices[:, :2].astype(np.float32)
    # Normalize to [0,1] range
    uv_min = uvs.min(axis=0)
    uv_max = uvs.max(axis=0)
    uv_rng = np.maximum(uv_max - uv_min, 1e-8)
    uvs = (uvs - uv_min) / uv_rng
    return uvs

def generate_uv_coordinates(mesh: trimesh.Trimesh):
    """
    Generate UV coordinates using xatlas if available, otherwise use simple planar mapping
    Returns: (mesh with expanded vertices, UV coordinates)
    """
    if not XATLAS_OK or len(mesh.vertices) == 0 or len(mesh.faces) == 0:
        # Fallback to simple planar UVs
        return mesh, generate_simple_uvs(mesh)
    
    try:
        # Use xatlas for high-quality UV unwrapping
        vmapping, new_indices, uvs = xatlas.parametrize(
            mesh.vertices.astype(np.float32),
            mesh.faces.astype(np.int32)
        )
        # Create new mesh with expanded vertices (duplicated at seams)
        mesh_expanded = trimesh.Trimesh(
            vertices=mesh.vertices[vmapping],
            faces=new_indices,
            process=False
        )
        repair.fix_normals(mesh_expanded)
        # Normalize UVs to [0,1] range
        uv_min = uvs.min(axis=0)
        uv_max = uvs.max(axis=0)
        uv_rng = np.maximum(uv_max - uv_min, 1e-8)
        uvs = ((uvs - uv_min) / uv_rng).astype(np.float32)
        return mesh_expanded, uvs
    except Exception as e:
        print(f"⚠️ xatlas failed ({e}); falling back to simple planar UVs")
        return mesh, generate_simple_uvs(mesh)

# ===============================
# OBJ File Writer
# ===============================
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine, pre_transform_orientation=1):
    """
    Save mesh to OBJ file with UV coordinates
    Applies affine transformation to convert from voxel space to world space
    pre_transform_orientation: -1 if axis order was swapped (zyx->xyz), +1 otherwise
    """
    # Determine if we need to flip face winding based on coordinate transformations
    total_det_sign = pre_transform_orientation
    if affine is not None:
        try:
            A = np.asarray(affine, dtype=np.float32)[:3, :3]
            detA = np.linalg.det(A)
            total_det_sign *= -1 if detA < 0 else 1
        except Exception:
            pass
    
    # Apply affine transformation to vertices (voxel space -> world space)
    if affine is not None:
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
    
    # Flip face winding if coordinate system is inverted
    if total_det_sign < 0:
        mesh.faces = mesh.faces[:, [0, 2, 1]]
    
    # Clean mesh before saving
    mesh = clean_and_orient(mesh, minimal=True)
    
    # Write OBJ file
    with open(output_path, "w") as f:
        # Write vertices
        for v in mesh.vertices:
            f.write(f"v {v[0]} {v[1]} {v[2]}\n")
        # Write texture coordinates
        for uv in uvs:
            f.write(f"vt {uv[0]} {uv[1]}\n")
        # Write faces (vertex index / texture index)
        for face in (mesh.faces + 1):
            f.write(f"f {face[0]}/{face[0]} {face[1]}/{face[1]} {face[2]}/{face[2]}\n")
    
    print(f"💾 Saved OBJ: {output_path}")

# ===============================
# 3D Texture Export Helpers
# ===============================
def _compute_stride_for_max_dim(shape_zyx, max_dim):
    """Calculate stride values to downsample volume to maximum dimension"""
    if max_dim is None:
        return (1, 1, 1)
    z, y, x = shape_zyx
    sx = max(1, int(np.ceil(x / max_dim)))
    sy = max(1, int(np.ceil(y / max_dim)))
    sz = max(1, int(np.ceil(z / max_dim)))
    return (sz, sy, sx)

def _compute_ct_bounds_from_affine(shape_xyz, affine_4x4, stride_xyz=(1,1,1)):
    """Compute bounding box of CT volume in world space using affine transformation"""
    X, Y, Z = shape_xyz
    sx, sy, sz = stride_xyz
    # Create scaling matrix
    S = np.eye(4, dtype=np.float64)
    S[0,0] = sx
    S[1,1] = sy
    S[2,2] = sz
    A = affine_4x4 @ S
    # Compute all 8 corners of the volume
    corners_ijk = np.array([
        [0,0,0], [X-1,0,0], [0,Y-1,0], [0,0,Z-1],
        [X-1,Y-1,0], [X-1,0,Z-1], [0,Y-1,Z-1], [X-1,Y-1,Z-1]
    ], dtype=np.float64)
    # Transform corners to world space
    corners_h = np.c_[corners_ijk, np.ones((8, 1), dtype=np.float64)]
    corners_xyz = (A @ corners_h.T).T[:, :3]
    return corners_xyz.min(0).astype(float), corners_xyz.max(0).astype(float)

def export_volume_3dtex(ct_path, output_dir,
                        hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
                        max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
                        affine_override=None, segmentation_shape=None):
    """
    Export CT volume as 3D texture for rendering
    Normalizes Hounsfield units and optionally downsamples to reduce file size
    """
    print("🧊 Loading CT for 3D texture export:", ct_path)
    img = nib.load(ct_path)
    vol = img.get_fdata(dtype=np.float32)  # Volume in (Z,Y,X) order
    spacing_zyx = img.header.get_zooms()[:3]
    
    # Use provided affine or CT's native affine
    base_affine = affine_override if affine_override is not None else img.affine
    if affine_override is not None and not np.allclose(img.affine, affine_override, atol=1e-6):
        print("⚠️  WARNING: CT image affine differs from segmentation affine!")
    
    Z0_orig, Y0_orig, X0_orig = vol.shape
    print(f"📐 CT volume shape (Z,Y,X): ({Z0_orig}, {Y0_orig}, {X0_orig})")
    
    # Downsample if needed
    sz, sy, sx = _compute_stride_for_max_dim((Z0_orig, Y0_orig, X0_orig), max_dim)
    if (sz, sy, sx) != (1, 1, 1):
        print(f"🔻 Downsampling by stride (z,y,x)=({sz},{sy},{sx})")
        vol = vol[::sz, ::sy, ::sx]
        spacing_zyx = (spacing_zyx[0]*sz, spacing_zyx[1]*sy, spacing_zyx[2]*sx)
    
    # Normalize Hounsfield units to [0,1] range
    print(f"🎚️ Normalizing HU to [0,1] using window: [{hu_min}, {hu_max}]")
    vol = np.clip((vol - hu_min) / (hu_max - hu_min), 0.0, 1.0)
    
    Z, Y, X = vol.shape
    shape_xyz = (X, Y, Z)
    spacing_xyz = (spacing_zyx[2], spacing_zyx[1], spacing_zyx[0])
    
    # Determine bounds using segmentation shape if provided
    if segmentation_shape is not None:
        segZ, segY, segX = segmentation_shape
        shape_for_bounds = (segX, segY, segZ)
    else:
        shape_for_bounds = (X0_orig, Y0_orig, Z0_orig)
    
    # Compute bounding box in world space
    ct_min, ct_max = _compute_ct_bounds_from_affine(
        shape_xyz=shape_for_bounds, affine_4x4=base_affine, stride_xyz=(1,1,1)
    )
    print(f"📐 CT Bounds: min=({ct_min[0]:.2f}, {ct_min[1]:.2f}, {ct_min[2]:.2f}), "
          f"max=({ct_max[0]:.2f}, {ct_max[1]:.2f}, {ct_max[2]:.2f})")
    
    # Save volume data
    raw_path = os.path.join(output_dir, "ct_volume.bytes")
    meta_path = os.path.join(output_dir, "ct_volume.json")
    
    if use_r8:
        # Save as 8-bit unsigned integer
        (vol * 255.0 + 0.5).astype(np.uint8).tofile(raw_path)
        dtype_str = "R8"
    else:
        # Save as 16-bit half precision float
        vol.astype(np.float16).tofile(raw_path)
        dtype_str = "RHalf"
    
    # Save metadata
    meta = {
        "shape": [int(shape_xyz[0]), int(shape_xyz[1]), int(shape_xyz[2])],
        "order": "ZYX",
        "spacing": [float(spacing_xyz[0]), float(spacing_xyz[1]), float(spacing_xyz[2])],
        "hu_min": float(hu_min),
        "hu_max": float(hu_max),
        "dtype": dtype_str,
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
# Main Processing Function
# ===============================
def main(ct_path, output_dir, segmentation_task="heart"):
    """Main function: segment CT scan and generate 3D meshes with UV coordinates"""
    os.makedirs(output_dir, exist_ok=True)
    
    # Determine first task to establish coordinate system
    if segmentation_task.lower() in ("heart", "total"):
        first_task = "heartchambers_highres" if segmentation_task.lower() == "heart" else "total"
    else:
        first_task = segmentation_task.split(",")[0].strip()
    
    print(f"--- Running first task '{first_task}' to establish coordinate system ---")
    seg_data_for_affine, affine_for_save = run_totalsegmentator(ct_path, task=first_task, fast=False)
    print(f"📐 Segmentation data shape: {seg_data_for_affine.shape}")
    
    # Export 3D volume texture if enabled
    if EXPORT_VOLUME_3DTEX:
        export_volume_3dtex(
            ct_path, output_dir,
            hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
            affine_override=affine_for_save, segmentation_shape=seg_data_for_affine.shape
        )
    
    # Determine which tasks to run
    task_str = str(segmentation_task).strip().lower()
    if task_str == "heart":
        tasks_to_run = ["heartchambers_highres"]
    elif task_str == "total":
        tasks_to_run = ["total", "heartchambers_highres"]
    else:
        tasks_to_run = [t.strip() for t in str(segmentation_task).split(",") if t.strip()]
    
    processed_names = set()
    seeded = {first_task}
    
    def process_task(task, seg_data, affine, excluded_labels=None):
        """Process segmentation task: extract labels and generate meshes"""
        cmap = class_map.get(task, {})
        print(f"🧩 Processing task '{task}' with {len(cmap)} labels")
        
        # Normalize excluded labels to lowercase for case-insensitive matching
        excluded_lower = [label.lower() for label in (excluded_labels or [])]
        
        # Process each unique label in segmentation
        for label_id in np.unique(seg_data):
            if int(label_id) == 0:  # Skip background
                continue
            
            # Get label name from class map
            label_name = cmap.get(int(label_id), None)
            if not label_name:
                # Fallback: search by value
                for k, v in cmap.items():
                    if v == int(label_id):
                        label_name = k
                        break
            if not label_name:
                label_name = f"{task}_label_{int(label_id)}"
            
            # Skip if excluded
            lname = label_name.lower()
            if excluded_lower and lname in excluded_lower:
                print(f"⏭️  Skipping excluded label: {label_name}")
                continue
            
            # Skip if already processed
            if lname in processed_names:
                continue
            
            print(f"🔹 Meshing: {label_name}")
            mask = (seg_data == int(label_id))
            if not mask.any():
                continue
            
            try:
                # Smooth mask for better mesh quality
                smoothed = gaussian_filter(mask.astype(np.float32), sigma=SMOOTH_SIGMA)
                
                # Generate mesh using marching cubes (returns vertices in z,y,x order)
                verts_zyx, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5,
                    spacing=(1.0, 1.0, 1.0),
                    step_size=MARCHING_STEP, allow_degenerate=False
                )
                mesh_voxel_zyx = trimesh.Trimesh(vertices=verts_zyx, faces=faces, process=False)
                
                # Clean mesh
                mesh_voxel_zyx = clean_and_orient(mesh_voxel_zyx, minimal=True)
                
                # Optional: smooth geometry using Taubin smoothing
                if TAUBIN_OK and GEOM_TAUBIN_ITERS > 0:
                    try:
                        filter_taubin(mesh_voxel_zyx, lamb=0.5, nu=-0.53, iterations=int(GEOM_TAUBIN_ITERS))
                    except Exception as e:
                        print(f"⚠️ Geometry smoothing skipped: {e}")
                
                # Generate UV coordinates
                mesh_uv_voxel_zyx, uvs = generate_uv_coordinates(mesh_voxel_zyx)
                
                # Convert from (z,y,x) to (x,y,z) coordinate order
                # This is an odd permutation, so we'll need to flip face winding later
                if len(mesh_uv_voxel_zyx.vertices) > 0:
                    v = mesh_uv_voxel_zyx.vertices
                    mesh_uv_voxel_zyx.vertices = np.column_stack([v[:, 2], v[:, 1], v[:, 0]])
                
                # Save OBJ file
                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                save_obj_with_uvs_only(
                    mesh_uv_voxel_zyx, uvs, out_obj,
                    affine=affine, pre_transform_orientation=-1
                )
                
                processed_names.add(lname)
                
            except Exception as e:
                print(f"❌ Failed to mesh {label_name}: {e}")
    
    # Process first task (already loaded)
    print(f"--- Processing task '{first_task}' ---")
    # Apply exclusions only if processing "total" task
    excluded_for_first = EXCLUDED_LABELS_FROM_TOTAL if first_task == "total" else None
    process_task(first_task, seg_data_for_affine, affine_for_save, excluded_labels=excluded_for_first)
    
    # Process remaining tasks
    for task in tasks_to_run:
        if task in seeded:
            continue
        print(f"--- Running task '{task}' ---")
        seg_data, _ = run_totalsegmentator(ct_path, task=task, fast=False)
        # Apply exclusions only if processing "total" task
        excluded_for_task = EXCLUDED_LABELS_FROM_TOTAL if task == "total" else None
        process_task(task, seg_data, affine_for_save, excluded_labels=excluded_for_task)
    
    print("✅ All segmentations processed, OBJ files saved.")
    return True

if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes_uv_only"
    # "heart" -> only heartchambers_highres
    # "total" -> EVERYTHING from 'total' + heartchambers_highres (excludes heart-related labels from total)
    main(ct_path, output_dir, segmentation_task="total")
