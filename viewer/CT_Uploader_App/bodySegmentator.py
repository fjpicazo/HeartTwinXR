# segment_to_objs.py
# Requirements:
#   pip install monai matplotlib tqdm scikit-image trimesh nibabel
#   pip install torch --index-url https://download.pytorch.org/whl/cu128
#
# Usage:
#   from segment_to_objs import segment_to_objs
#   saved_paths = segment_to_objs("datasets/body/s0777/ct.nii.gz", "obj")

import os
import warnings
from typing import Dict, List, Optional, Tuple

import numpy as np
import torch
import nibabel as nib

from monai.networks.nets import SegResNet
from monai.transforms import LoadImage, ScaleIntensity, Resize, EnsureChannelFirst, Compose
from skimage import measure
import trimesh

# ----------------------------
# Optional label name mapping
# ----------------------------
# If you have a module like `from server import Labels` with Labels.get(id) -> name,
# this will use it; otherwise we'll fall back to "label_{id}".
def _get_label_name_lookup() -> Optional[Dict[int, str]]:
    try:
        from server import Labels  # your project-specific mapping
        # Build a callable wrapper that mirrors Labels.get
        return Labels  # assume Labels.get(int) -> str
    except Exception:
        return None

# ----------------------------
# Lazy model loader (cached)
# ----------------------------
_MODEL_CACHE: Optional[Tuple[torch.nn.Module, torch.device, Tuple[int, int, int]]] = None

def _load_model(
    model_path: str = "models/totalSegmentator.pt",
    resize_shape: Tuple[int, int, int] = (128, 128, 128),
) -> Tuple[torch.nn.Module, torch.device, Tuple[int, int, int]]:
    """Load the SegResNet model once and cache it."""
    global _MODEL_CACHE
    if _MODEL_CACHE is not None:
        return _MODEL_CACHE

    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")

    model = SegResNet(
        spatial_dims=3,
        in_channels=1,
        out_channels=105,  # number of labels this checkpoint predicts
        init_filters=32,
        dropout_prob=0.2,
    )

    # Load weights onto the correct device
    state_dict = torch.load(model_path, map_location=device)
    model.load_state_dict(state_dict)
    model.to(device)
    model.eval()

    _MODEL_CACHE = (model, device, resize_shape)
    return _MODEL_CACHE

# ----------------------------
# Core function
# ----------------------------
def segment_to_objs(
    nifti_path: str,
    output_dir: str,
    *,
    model_path: str = "models/totalSegmentator.pt",
    resize_shape: Tuple[int, int, int] = (128, 128, 128),
    save_segmentation_nii: bool = True,
) -> List[str]:
    """
    Run 3D segmentation on a NIfTI (.nii.gz) volume and export one .obj per label.

    Parameters
    ----------
    nifti_path : str
        Path to the input .nii.gz file.
    output_dir : str
        Directory where .obj meshes (and optional segmentation .nii.gz) will be saved.
    model_path : str, optional
        Path to the MONAI SegResNet checkpoint (.pt). Default "models/totalSegmentator.pt".
    resize_shape : (D, H, W), optional
        Input volume is resized to this shape before inference. Default (128,128,128).
    save_segmentation_nii : bool, optional
        If True, writes segmentation_output.nii.gz in output_dir. Note: if you resize,
        the affine will *not* match the original spacing/shape.

    Returns
    -------
    List[str]
        List of file paths to saved .obj meshes.
    """
    os.makedirs(output_dir, exist_ok=True)

    # Load model (cached)
    model, device, cached_resize = _load_model(model_path=model_path, resize_shape=resize_shape)
    if cached_resize != resize_shape:
        warnings.warn(
            f"Model cache was initialized with resize={cached_resize}; "
            f"requested {resize_shape}. Using cached {cached_resize}."
        )
        resize_shape = cached_resize

    # Build preprocessing transforms
    transform = Compose([
        LoadImage(image_only=True),
        EnsureChannelFirst(),
        ScaleIntensity(),
        Resize(resize_shape),
    ])

    # Load & preprocess image
    input_image = transform(nifti_path)          # torch.Tensor [C, D, H, W]
    input_tensor = input_image.unsqueeze(0)      # [B, C, D, H, W]
    input_tensor = input_tensor.to(device)

    # Inference
    with torch.no_grad():
        logits = model(input_tensor)

    # Convert to label map
    segmentation = torch.argmax(logits, dim=1).squeeze(0).cpu().numpy().astype(np.uint16)

    # Optionally save segmentation as NIfTI
    if save_segmentation_nii:
        try:
            # If shapes match original volume, reuse its affine; otherwise use identity
            orig_img = nib.load(nifti_path)
            orig_affine = orig_img.affine
            if orig_img.shape == segmentation.shape:
                seg_affine = orig_affine
            else:
                seg_affine = np.eye(4)
                warnings.warn(
                    "Segmentation shape differs from original due to resizing; "
                    "saving with identity affine."
                )

            seg_path = os.path.join(output_dir, "segmentation_output.nii.gz")
            nib.save(nib.Nifti1Image(segmentation.astype(np.uint8), seg_affine), seg_path)
            print(f"✅ Saved segmentation NIfTI: {seg_path}")
        except Exception as e:
            warnings.warn(f"Could not save segmentation NIfTI: {e}")

    # Prepare label naming
    labels_module = _get_label_name_lookup()
    def _label_name(idx: int) -> str:
        if labels_module is not None and hasattr(labels_module, "get"):
            try:
                name = labels_module.get(int(idx))
                if name:  # non-empty string
                    return str(name)
            except Exception:
                pass
        return f"label_{int(idx)}"

    # Marching cubes for each label
    saved_obj_paths: List[str] = []
    unique_labels = np.unique(segmentation)
    for label in unique_labels:
        if label == 0:
            continue  # skip background

        binary_mask = (segmentation == label).astype(np.uint8)

        # Skip tiny components to avoid marching_cubes failures
        if binary_mask.sum() < 50:
            # too few voxels; likely noise
            continue

        try:
            # skimage returns vertices in voxel coordinates; no spacing applied here
            verts, faces, normals, values = measure.marching_cubes(binary_mask, level=0.5)
            mesh = trimesh.Trimesh(vertices=verts, faces=faces, vertex_normals=normals, process=False)

            # Name & save
            name = _label_name(int(label))
            # sanitize filename
            safe_name = "".join(c if c.isalnum() or c in "-_." else "_" for c in name)
            out_path = os.path.join(output_dir, f"{safe_name}.obj")
            mesh.export(out_path)
            saved_obj_paths.append(out_path)
            print(f"✅ Saved: {out_path}")
        except Exception as e:
            print(f"❌ Could not generate mesh for label {label}: {e}")

    print(f"Unique labels in prediction: {unique_labels.tolist()}")
    return saved_obj_paths

# Optional: quick CLI entry
if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description="Segment NIfTI and export label meshes to .obj")
    parser.add_argument("nifti_path", help="Path to input .nii or .nii.gz")
    parser.add_argument("output_dir", help="Directory to save .obj files (and optional segmentation)")
    parser.add_argument("--model_path", default="models/totalSegmentator.pt", help="Path to model weights")
    parser.add_argument("--resize", type=int, nargs=3, default=(128, 128, 128), help="Resize D H W")
    parser.add_argument("--no-save-seg", action="store_true", help="Do not write segmentation_output.nii.gz")
    args = parser.parse_args()

    segment_to_objs(
        args.nifti_path,
        args.output_dir,
        model_path=args.model_path,
        resize_shape=tuple(args.resize),
        save_segmentation_nii=not args.no_save_seg,
    )
