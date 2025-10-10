import os
import numpy as np
import nibabel as nib
from scipy import ndimage
import keras


# ==============================================================
# 🔹 Load the trained 3D CNN model once at import
# ==============================================================
MODEL_PATH = r"D:\My Stuff\Coding\z_EdTech_2025_AI_Heart_Defects\CT_Uploader_App\HealthyVsSickClassifier\ct_3dcnn_final.keras"
assert os.path.exists(MODEL_PATH), f"❌ Model not found: {MODEL_PATH}"
model = keras.models.load_model(MODEL_PATH)
print(f"✅ Model loaded successfully from:\n  {MODEL_PATH}\n")


# ==============================================================
# 🧠 Preprocessing
# ==============================================================

def read_nifti_file(filepath: str) -> np.ndarray:
    """Load NIfTI and apply HU range correction if needed."""
    img = nib.load(filepath)
    vol = img.get_fdata().astype(np.float32)

    # Shift HU values if in 0–4095 range
    if vol.max() > 2048:
        vol -= 1024.0
    return vol


def normalize(volume: np.ndarray, p_lo: float = 1, p_hi: float = 99, eps: float = 1e-6) -> np.ndarray:
    """Percentile clipping and normalization to [0,1]."""
    lo, hi = np.percentile(volume, [p_lo, p_hi])
    if hi <= lo:
        return np.zeros_like(volume, dtype=np.float32)
    volume = np.clip(volume, lo, hi)
    volume = (volume - lo) / (hi - lo + eps)
    return volume.astype(np.float32)


def resize_volume(img: np.ndarray,
                  desired_depth: int = 64,
                  desired_width: int = 128,
                  desired_height: int = 128) -> np.ndarray:
    """Resize 3D volume to model input shape."""
    current_depth, current_width, current_height = img.shape[-1], img.shape[0], img.shape[1]

    depth_factor  = desired_depth  / max(current_depth, 1)
    width_factor  = desired_width  / max(current_width, 1)
    height_factor = desired_height / max(current_height, 1)

    img = ndimage.zoom(img, (width_factor, height_factor, depth_factor), order=3)
    return img.astype(np.float32)


def process_scan(path: str) -> np.ndarray:
    """End-to-end preprocessing for model input."""
    if not os.path.exists(path):
        raise FileNotFoundError(f"❌ CT file not found: {path}")

    vol = read_nifti_file(path)
    vol = normalize(vol)
    vol = resize_volume(vol)

    vol = np.expand_dims(vol, axis=(0, -1))  # (1,128,128,64,1)
    return vol


# ==============================================================
# 🔍 Inference
# ==============================================================

def classify_ct_scan(path: str):
    """Run inference and return structured result."""
    ct_array = process_scan(path)
    pred_prob = float(model.predict(ct_array, verbose=0)[0][0])
    is_sick = pred_prob > 0.5
    label = "🫀 Sick (Abnormal)" if is_sick else "💚 Healthy (Normal)"
    confidence = pred_prob if is_sick else 1 - pred_prob
    return {"label": label, "confidence": confidence, "raw": pred_prob}


# ==============================================================
# 🧩 Main Function — clean callable entry point
# ==============================================================

def main(ct_path: str) -> str:
    """
    Main entry: takes a CT/MRI file path and returns confidence string.
    Example output: "💚 Healthy (Normal) — Confidence: 0.876"
    """
    try:
        result = classify_ct_scan(ct_path)
        return f"{result['label']} — Confidence: {result['confidence']:.3f}"
    except Exception as e:
        return f"❌ Error processing scan: {e}"


# ==============================================================
# 🧪 Example usage
# ==============================================================

if __name__ == "__main__":
    TEST_PATH = r"D:\My Stuff\ct_1127_image.nii.gz"
    output = main(TEST_PATH)
    print(output)
