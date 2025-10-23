import os
import numpy as np
import nibabel as nib
from scipy import ndimage
import keras

# Resolve the model path relative to this file so it works on macOS and Windows
MODEL_PATH = os.path.join(os.path.dirname(__file__), "ct_3dcnn_final.keras")
_model = None

def get_model():
    global _model
    if _model is None:
        assert os.path.exists(MODEL_PATH), f"❌ Model not found: {MODEL_PATH}"
        print(f"🧠 Loading Healthy-vs-Sick model from:\n  {MODEL_PATH}")
        _model = keras.models.load_model(MODEL_PATH)
        print("✅ Model loaded successfully.\n")
    return _model


def read_nifti_file(filepath: str):
    img = nib.load(filepath)
    vol = img.get_fdata().astype(np.float32)
    if vol.max() > 2048:
        vol -= 1024.0
    return vol

def normalize(volume, p_lo=1, p_hi=99, eps=1e-6):
    lo, hi = np.percentile(volume, [p_lo, p_hi])
    if hi <= lo:
        return np.zeros_like(volume, np.float32)
    volume = np.clip(volume, lo, hi)
    volume = (volume - lo) / (hi - lo + eps)
    return volume.astype(np.float32)

def resize_volume(img, depth=64, width=128, height=128):
    d, w, h = img.shape[-1], img.shape[0], img.shape[1]
    img = ndimage.zoom(img, (width / max(w,1), height / max(h,1), depth / max(d,1)), order=3)
    return img.astype(np.float32)

def process_scan(path: str):
    if not os.path.exists(path):
        raise FileNotFoundError(f"❌ CT file not found: {path}")
    vol = read_nifti_file(path)
    vol = normalize(vol)
    vol = resize_volume(vol)
    return np.expand_dims(vol, axis=(0,-1))  # (1,128,128,64,1)

def classify_ct_scan(path: str):
    model = get_model()
    ct_array = process_scan(path)
    prob = float(model.predict(ct_array, verbose=0)[0][0])
    sick = prob > 0.5
    return {
        "label": "Sick" if sick else "Healthy",
        "confidence": float(prob if sick else 1 - prob),
        "raw_prob": prob,
        "is_sick": bool(sick)
    }

def main(ct_path: str) -> dict:
    """Return structured result instead of string for GUI."""
    try:
        return classify_ct_scan(ct_path)
    except Exception as e:
        return {"error": str(e)}
