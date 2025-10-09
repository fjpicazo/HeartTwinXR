import os
import numpy as np
import nibabel as nib
from scipy import ndimage
import keras

# === Load the trained 3D CNN model ===
MODEL_PATH = r"D:\My Stuff\Coding\z_EdTech_2025_AI_Heart_Defects\CT_Uploader_App\HealthyVsSickClassifier\ct_3dcnn_final.keras"
assert os.path.exists(MODEL_PATH), f"❌ Model not found: {MODEL_PATH}"
model = keras.models.load_model(MODEL_PATH)
print(f"✅ Model loaded successfully from:\n  {MODEL_PATH}\n")


# ==============================================================
# 🧠 Preprocessing (identical to training pipeline)
# ==============================================================

def read_nifti_file(filepath: str) -> np.ndarray:
    """Load NIfTI and convert to HU if needed."""
    img = nib.load(filepath)
    vol = img.get_fdata().astype(np.float32)

    # Heuristic HU shift if dynamic range looks like 0–4095
    if vol.max() > 2048:
        vol -= 1024.0
    return vol


def normalize(volume: np.ndarray, p_lo: float = 1, p_hi: float = 99, eps: float = 1e-6) -> np.ndarray:
    """Robust percentile window → clip → scale to [0,1]."""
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
    """Resize 3D volume to model input shape (W,H,D) using cubic interpolation."""
    current_depth  = img.shape[-1]
    current_width  = img.shape[0]
    current_height = img.shape[1]

    depth_factor  = desired_depth  / max(current_depth, 1)
    width_factor  = desired_width  / max(current_width, 1)
    height_factor = desired_height / max(current_height, 1)

    # Cubic interpolation for smoother anatomical surfaces
    img = ndimage.zoom(img, (width_factor, height_factor, depth_factor), order=3)
    return img.astype(np.float32)


def process_scan(path: str) -> np.ndarray:
    """End-to-end preprocessing: load → HU fix → normalize → resize → batchify."""
    if not os.path.exists(path):
        raise FileNotFoundError(f"❌ CT file not found: {path}")

    vol = read_nifti_file(path)
    vol = normalize(vol, p_lo=1, p_hi=99)
    vol = resize_volume(vol)

    # Add batch + channel dims → (1,128,128,64,1)
    vol = np.expand_dims(vol, axis=(0, -1))
    print(f"📦 Preprocessed {os.path.basename(path)} "
          f"| shape={vol.shape} | range=({vol.min():.3f},{vol.max():.3f})")
    return vol

# ==============================================================
# 🔍 Inference
# ==============================================================

def classify_ct_scan(path: str):
    """Run inference and return structured result dict."""
    ct_array = process_scan(path)

    # Predict probability of 'Sick' (1)
    pred_prob = float(model.predict(ct_array, verbose=0)[0][0])
    label = "🫀 Sick (Abnormal)" if pred_prob > 0.5 else "💚 Healthy (Normal)"
    confidence = pred_prob if pred_prob > 0.5 else 1 - pred_prob

    print("\n========== RESULT ==========")
    print(f"Raw output (p_sick): {pred_prob:.4f}")
    print(f"Predicted class:     {label}")
    print(f"Confidence:          {confidence:.3f}")
    print("============================\n")

    return {"label": label, "confidence": confidence, "raw": pred_prob}

# ==============================================================
# 🧪 Example Run
# ==============================================================

TEST_PATH = r"D:\My Stuff\ct_1127_image.nii.gz"
result = classify_ct_scan(TEST_PATH)
