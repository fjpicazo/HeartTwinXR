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
MARCHING_STEP = 2           # Step size for marching cubes (higher = fewer triangles)
GEOM_TAUBIN_ITERS = 3       # Number of smoothing iterations on mesh geometry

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
    seg_data = seg_img.get_fdata()
    
    # Log segmentation data quality
    unique_labels = np.unique(seg_data)
    non_zero_voxels = np.count_nonzero(seg_data)
    total_voxels = seg_data.size
    non_zero_percent = (non_zero_voxels / total_voxels * 100) if total_voxels > 0 else 0.0
    
    print(f"✅ Segmentation done ({task})")
    print(f"📊 Segmentation Quality:")
    print(f"   Shape: {seg_data.shape}, dtype: {seg_data.dtype}")
    print(f"   Unique labels: {len(unique_labels)} (IDs: {unique_labels[:10]}{'...' if len(unique_labels) > 10 else ''})")
    print(f"   Non-zero voxels: {non_zero_voxels:,} / {total_voxels:,} ({non_zero_percent:.2f}%)")
    
    # Return segmentation data and affine matrix for coordinate transformation
    return seg_data, seg_img.affine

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
def save_obj_with_uvs_only(mesh: trimesh.Trimesh, uvs, output_path, affine, pre_transform_orientation=1, apply_unity_x_flip=False):
    """
    Save mesh to OBJ file with UV coordinates
    Applies affine transformation to convert from voxel space to world space
    pre_transform_orientation: -1 if axis order was swapped (zyx->xyz), +1 otherwise
    apply_unity_x_flip: If True, apply X-axis flip to match Unity's OBJ importer coordinate system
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
    # The affine matrix is designed to convert (i,j,k) voxel coords to (x,y,z) world coords.
    if affine is not None:
        verts_h = np.c_[mesh.vertices, np.ones((len(mesh.vertices), 1), dtype=np.float32)]
        mesh.vertices = (affine @ verts_h.T).T[:, :3].astype(np.float32)
    
    # CRITICAL FIX: Apply X-axis flip for Unity coordinate system if needed
    # Unity's OBJ importer flips X-axis (right-handed to left-handed), so we pre-flip
    # to compensate. This ensures meshes align correctly with CT volume textures.
    if apply_unity_x_flip:
        mesh.vertices[:, 0] = -mesh.vertices[:, 0]  # Flip X-axis
        total_det_sign *= -1  # Flip affects face winding
    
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
def _compute_stride_for_max_dim(shape_ijk, max_dim): # Renamed for clarity: ijk as in array indexing
    """Calculate stride values to downsample volume to maximum dimension"""
    if max_dim is None:
        return (1, 1, 1)
    
    dim0, dim1, dim2 = shape_ijk
    s0 = max(1, int(np.ceil(dim0 / max_dim)))
    s1 = max(1, int(np.ceil(dim1 / max_dim)))
    s2 = max(1, int(np.ceil(dim2 / max_dim)))
    return (s0, s1, s2)

def _compute_ct_bounds_from_affine(shape_ijk, affine_4x4, stride_ijk=(1,1,1)): # Renamed shape_xyz to shape_ijk
    """Compute bounding box of CT volume in world space using affine transformation"""
    D0, D1, D2 = shape_ijk # Use D0,D1,D2 for array dimensions
    s0, s1, s2 = stride_ijk
    # Create scaling matrix
    S = np.eye(4, dtype=np.float64)
    S[0,0] = s0 # Apply strides to the scaling matrix dimensions
    S[1,1] = s1
    S[2,2] = s2
    A = affine_4x4 @ S
    # Compute all 8 corners of the volume in (i,j,k) voxel coordinates
    corners_ijk = np.array([
        [0,0,0], [D0-1,0,0], [0,D1-1,0], [0,0,D2-1],
        [D0-1,D1-1,0], [D0-1,0,D2-1], [0,D1-1,D2-1], [D0-1,D1-1,D2-1]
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
    vol = img.get_fdata(dtype=np.float32)  # Volume in (dim0, dim1, dim2) order
    spacing_ijk = img.header.get_zooms()[:3] # (spacing_dim0, spacing_dim1, spacing_dim2)
    
    # CRITICAL FIX: Always use CT image's own affine for bounds calculation
    # The bounds must represent where the CT volume actually is in world space,
    # not where the segmentation is. The segmentation affine is only for mesh transformations.
    ct_affine = img.affine  # Always use CT's own affine for bounds
    
    # Log affine comparison if segmentation affine was provided
    if affine_override is not None:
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
    # Your log proves (D0,D1) are X,Y and D2 is Z.
    print(f"📐 CT volume shape (dim0, dim1, dim2) - (X, Y, Z): ({D0_orig}, {D1_orig}, {D2_orig})")
    
    # Log shape comparison if segmentation shape was provided
    if segmentation_shape is not None:
        if segmentation_shape != (D0_orig, D1_orig, D2_orig):
            print(f"⚠️  WARNING: CT volume shape differs from segmentation shape!")
            print(f"   CT shape: ({D0_orig}, {D1_orig}, {D2_orig})")
            print(f"   Segmentation shape: {segmentation_shape}")
            print(f"   📌 Using CT's own shape for bounds calculation (correct for material alignment)")
        else:
            print(f"✅ CT and segmentation shapes match")
    
    # Downsample if needed
    s0, s1, s2 = _compute_stride_for_max_dim((D0_orig, D1_orig, D2_orig), max_dim)
    if (s0, s1, s2) != (1, 1, 1):
        print(f"🔻 Downsampling by stride (sX,sY,sZ)=({s0},{s1},{s2})")
        vol = vol[::s0, ::s1, ::s2]
        spacing_ijk = (spacing_ijk[0]*s0, spacing_ijk[1]*s1, spacing_ijk[2]*s2)
    
    # Normalize Hounsfield units to [0,1] range
    print(f"🎚️ Normalizing HU to [0,1] using window: [{hu_min}, {hu_max}]")
    vol = np.clip((vol - hu_min) / (hu_max - hu_min), 0.0, 1.0)
    
    # ---
    # --- THIS IS THE CRITICAL FIX for the black texture ---
    # `vol` is currently in (X, Y, Z) order.
    # Unity's `SetPixelData(byte[])` expects bytes in (Z, Y, X) order.
    # We transpose the array to (Z, Y, X) before saving.
    #
    print(f"🔄 Transposing 3D texture from (X,Y,Z) to (Z,Y,X) for Unity's Z-major byte order")
    vol_for_unity_ZYX = vol.transpose(2, 1, 0)
    # --- END FIX ---
    
    # The SHAPE in the JSON must remain (X, Y, Z) for the C# script.
    shape_for_json = vol.shape # (X, Y, Z)
    spacing_for_json = spacing_ijk # (spX, spY, spZ)
    
    print(f"📐 Final texture shape (X,Y,Z) in JSON: ({shape_for_json[0]}, {shape_for_json[1]}, {shape_for_json[2]})")

    # CRITICAL FIX: Always use CT volume's own shape for bounds calculation
    # The bounds must represent the actual CT volume's world space position,
    # not the segmentation's dimensions. This ensures 3D materials align correctly.
    shape_for_bounds = (D0_orig, D1_orig, D2_orig)  # Always use actual CT volume shape
    
    # Compute bounding box in world space using CT's own affine and shape
    # This ensures the bounds represent where the CT volume actually is,
    # which is critical for Unity material alignment
    print(f"📐 Computing CT bounds using CT's own affine and shape: {shape_for_bounds}")
    ct_min, ct_max = _compute_ct_bounds_from_affine(
        shape_ijk=shape_for_bounds, affine_4x4=ct_affine, stride_ijk=(1,1,1)
    )
    print(f"📐 CT Bounds: min=({ct_min[0]:.2f}, {ct_min[1]:.2f}, {ct_min[2]:.2f}), "
          f"max=({ct_max[0]:.2f}, {ct_max[1]:.2f}, {ct_max[2]:.2f})")
    
    # Save volume data
    raw_path = os.path.join(output_dir, "ct_volume.bytes")
    meta_path = os.path.join(output_dir, "ct_volume.json")
    
    if use_r8:
        # Save as 8-bit unsigned integer
        (vol_for_unity_ZYX * 255.0 + 0.5).astype(np.uint8).tofile(raw_path) # Use (Z,Y,X) bytes
        dtype_str = "R8"
    else:
        vol_for_unity_ZYX.astype(np.float16).tofile(raw_path) # Use (Z,Y,X) bytes
        dtype_str = "RHalf"
    
    # Save metadata
    meta = {
        "shape": [int(shape_for_json[0]), int(shape_for_json[1]), int(shape_for_json[2])], # Use (X,Y,Z) shape
        "order": "XYZ_Shape_ZYX_Bytes", # Explicitly state the mismatch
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
def main(ct_path, output_dir, segmentation_task="heart", needs_unity_x_flip=False):
    """
    Main function: segment CT scan and generate 3D meshes with UV coordinates
    
    Args:
        ct_path: Path to CT scan file
        output_dir: Output directory for meshes
        segmentation_task: Segmentation task to run
        needs_unity_x_flip: If True, apply X-axis flip to meshes for Unity coordinate system
    """
    os.makedirs(output_dir, exist_ok=True)
    
    if segmentation_task.lower() in ("heart", "total"):
        first_task = "heartchambers_highres" if segmentation_task.lower() == "heart" else "total"
    else:
        first_task = segmentation_task.split(",")[0].strip()
    
    print(f"--- Running first task '{first_task}' to establish coordinate system ---")
    seg_data_for_affine, affine_for_save = run_totalsegmentator(ct_path, task=first_task, fast=False)
    print(f"📐 Segmentation data shape: {seg_data_for_affine.shape}")
    print(f"📐 Affine matrix shape: {affine_for_save.shape}")
    print(f"📐 Affine matrix:\n{affine_for_save}")
    
    # CRITICAL FIX: Load CT's own affine for mesh transformation
    # Meshes must use the same affine as CT bounds to ensure proper alignment
    ct_img = nib.load(ct_path)
    ct_affine_for_meshes = ct_img.affine  # Use CT's own affine for mesh transformation
    
    # Compare CT and segmentation affines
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
    
    # Log Unity coordinate system adjustment
    if needs_unity_x_flip:
        print(f"🔄 Unity X-axis flip will be applied to meshes for coordinate system compatibility")
    
    if EXPORT_VOLUME_3DTEX:
        export_volume_3dtex(
            ct_path, output_dir,
            hu_min=VOLUME_HU_MIN, hu_max=VOLUME_HU_MAX,
            max_dim=VOLUME_MAX_DIM, use_r8=VOLUME_FORMAT_R8,
            affine_override=affine_for_save, segmentation_shape=seg_data_for_affine.shape
        )
    
    task_str = str(segmentation_task).strip().lower()
    if task_str == "heart":
        tasks_to_run = ["heartchambers_highres"]
    elif task_str == "total":
        tasks_to_run = ["total", "heartchambers_highres"]
    else:
        tasks_to_run = [t.strip() for t in str(segmentation_task).split(",") if t.strip()]
    
    processed_names = set()
    seeded = {first_task}
    
    def process_task(task, seg_data, affine, excluded_labels=None, apply_unity_x_flip=False):
        """Process segmentation task: extract labels and generate meshes"""
        cmap = class_map.get(task, {})
        print(f"🧩 Processing task '{task}' with {len(cmap)} labels")
        
        excluded_lower = [label.lower() for label in (excluded_labels or [])]
        
        for label_id in np.unique(seg_data):
            if int(label_id) == 0:
                continue
            
            label_name = cmap.get(int(label_id), None)
            if not label_name:
                for k, v in cmap.items():
                    if v == int(label_id):
                        label_name = k
                        break
            if not label_name:
                label_name = f"{task}_label_{int(label_id)}"
            
            lname = label_name.lower()
            if excluded_lower and lname in excluded_lower:
                print(f"⏭️  Skipping excluded label: {label_name}")
                continue
            
            if lname in processed_names:
                continue
            
            print(f"🔹 Meshing: {label_name}")
            mask = (seg_data == int(label_id))
            
            # Log mask statistics
            mask_voxels = np.count_nonzero(mask)
            mask_percent = (mask_voxels / mask.size * 100) if mask.size > 0 else 0.0
            print(f"   Mask: {mask_voxels:,} voxels ({mask_percent:.4f}% of volume)")

            if not mask.any():
                print(f"   ⚠️  Empty mask, skipping")
                continue
            
            try:
                smoothed = gaussian_filter(mask.astype(np.float32), sigma=SMOOTH_SIGMA)
                
                # Generate mesh using marching cubes
                # Vertices are in (dim0, dim1, dim2) order, matching the input array
                verts_ijk, faces, _, _ = measure.marching_cubes(
                    smoothed, level=0.5,
                    spacing=(1.0, 1.0, 1.0),
                    step_size=MARCHING_STEP, allow_degenerate=False
                )
                
                # Log mesh generation statistics
                print(f"   📐 Marching cubes: {len(verts_ijk):,} vertices, {len(faces):,} faces")
                
                mesh_voxel_ijk = trimesh.Trimesh(vertices=verts_ijk, faces=faces, process=False)
                
                mesh_voxel_ijk = clean_and_orient(mesh_voxel_ijk, minimal=True)
                
                # Log cleaned mesh statistics
                print(f"   🧹 After cleaning: {len(mesh_voxel_ijk.vertices):,} vertices, {len(mesh_voxel_ijk.faces):,} faces")
                
                # Calculate mesh volume (in voxel space)
                try:
                    mesh_volume = mesh_voxel_ijk.volume
                    print(f"   📦 Mesh volume: {mesh_volume:,.2f} voxel³")
                except Exception:
                    mesh_volume = 0.0
                    print(f"   ⚠️  Could not calculate mesh volume")
                
                if TAUBIN_OK and GEOM_TAUBIN_ITERS > 0:
                    try:
                        filter_taubin(mesh_voxel_ijk, lamb=0.5, nu=-0.53, iterations=int(GEOM_TAUBIN_ITERS))
                        print(f"   ✨ Applied Taubin smoothing ({GEOM_TAUBIN_ITERS} iterations)")
                    except Exception as e:
                        print(f"   ⚠️ Geometry smoothing skipped: {e}")
                
                # Generate UV coordinates
                # The mesh_uv_voxel_ijk is still in (dim0, dim1, dim2) voxel space
                mesh_uv_voxel_ijk, uvs = generate_uv_coordinates(mesh_voxel_ijk)
                
                # Log UV generation
                print(f"   🎨 UV coordinates: {len(uvs):,} UVs generated")
                
                # --- NO COORDINATE SWAP HERE ---
                # The affine matrix handles the transformation from (dim0, dim1, dim2) voxel
                # coordinates to (X,Y,Z) world coordinates directly.
                
                # Save OBJ file
                out_obj = os.path.join(output_dir, f"{label_name}.obj")
                save_obj_with_uvs_only(
                    mesh_uv_voxel_ijk, uvs, out_obj,
                    affine=affine, 
                    pre_transform_orientation=1, # Keep at 1: no axis swap done by us
                    apply_unity_x_flip=apply_unity_x_flip
                )
                
                # Log final mesh quality
                final_vertices = len(mesh_uv_voxel_ijk.vertices)
                final_faces = len(mesh_uv_voxel_ijk.faces)
                mesh_completeness = (final_vertices / len(verts_ijk) * 100) if len(verts_ijk) > 0 else 0.0
                
                print(f"   ✅ Saved: {out_obj}")
                print(f"   📊 Final mesh: {final_vertices:,} vertices, {final_faces:,} faces")
                print(f"   📈 Mesh completeness: {mesh_completeness:.2f}% (vertices preserved)")
                
                # Warn if significant mesh loss
                if mesh_completeness < 50.0:
                    print(f"   ⚠️  WARNING: Significant mesh loss detected ({100-mesh_completeness:.2f}% vertices lost)!")
                
                processed_names.add(lname)
                
            except Exception as e:
                import traceback
                traceback.print_exc()
                print(f"❌ Failed to mesh {label_name}: {e}")
    
    # Process first task (already loaded)
    # CRITICAL FIX: Use CT's affine for mesh transformation, not segmentation affine
    # This ensures meshes are in the same coordinate space as CT bounds
    print(f"--- Processing task '{first_task}' ---")
    excluded_for_first = EXCLUDED_LABELS_FROM_TOTAL if first_task == "total" else None
    process_task(first_task, seg_data_for_affine, ct_affine_for_meshes, excluded_labels=excluded_for_first, apply_unity_x_flip=needs_unity_x_flip)
    
    # Process remaining tasks
    for task in tasks_to_run:
        if task in seeded:
            continue
        print(f"--- Running task '{task}' ---")
        seg_data, _ = run_totalsegmentator(ct_path, task=task, fast=False)
        excluded_for_task = EXCLUDED_LABELS_FROM_TOTAL if task == "total" else None
        # Use CT's affine for all mesh transformations to ensure alignment with CT bounds
        process_task(task, seg_data, ct_affine_for_meshes, excluded_labels=excluded_for_task, apply_unity_x_flip=needs_unity_x_flip)
    
    # Log final summary
    print("=" * 80)
    print("✅ All segmentations processed, OBJ files saved.")
    print(f"📊 Summary:")
    print(f"   Processed {len(processed_names)} unique organ parts")
    print(f"   Output directory: {output_dir}")
    
    # List generated OBJ files
    obj_files = [f for f in os.listdir(output_dir) if f.endswith('.obj')]
    if obj_files:
        print(f"   Generated {len(obj_files)} OBJ file(s):")
        for obj_file in sorted(obj_files):
            obj_path = os.path.join(output_dir, obj_file)
            file_size = os.path.getsize(obj_path) / (1024 * 1024)  # Size in MB
            print(f"      - {obj_file} ({file_size:.2f} MB)")
    else:
        print(f"   ⚠️  No OBJ files found in output directory!")
    
    print("=" * 80)
    return True

if __name__ == "__main__":
    ct_path = "scanToObjOutput/input_scan.nii.gz"
    output_dir = "scanToObjOutput/meshes_uv_only"
    # "heart" -> only heartchambers_highres
    # "total" -> EVERYTHING from 'total' + heartchambers_highres (excludes heart-related labels from total)
    main(ct_path, output_dir, segmentation_task="total")