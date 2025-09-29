import torch
import json
import torch.nn as nn
import torch.nn.functional as F
import numpy as np
import os
import nibabel as nib
from math import gcd
from scipy.ndimage import zoom

# --- Helper function for Group Normalization ---
def _gn_groups(channels: int, max_groups: int = 8) -> int:
    g = min(max_groups, channels)
    for k in range(g, 0, -1):
        if channels % k == 0:
            return k
    return 1

# --- Model Building Block ---
class ResidualBlock3D(nn.Module):
    def __init__(self, in_channels, out_channels, stride=1, max_gn_groups: int = 8):
        super().__init__()
        gn = lambda c: nn.GroupNorm(num_groups=_gn_groups(c, max_gn_groups), num_channels=c)

        self.conv1 = nn.Conv3d(in_channels, out_channels, kernel_size=3,
                               stride=stride, padding=1, bias=False)
        self.bn1   = gn(out_channels)
        self.conv2 = nn.Conv3d(out_channels, out_channels, kernel_size=3,
                               stride=1, padding=1, bias=False)
        self.bn2   = gn(out_channels)

        self.shortcut = nn.Sequential()
        if stride != 1 or in_channels != out_channels:
            self.shortcut = nn.Sequential(
                nn.Conv3d(in_channels, out_channels, kernel_size=1, stride=stride, bias=False),
                gn(out_channels)
            )

    def forward(self, x):
        residual = x
        out = F.relu(self.bn1(self.conv1(x)))
        out = self.bn2(self.conv2(out))
        out += self.shortcut(residual)
        return F.relu(out)

# --- The Main Model Architecture ---
class ResNet3D_Medical(nn.Module):
    def __init__(self, input_channels=1, num_classes=2,
                 stage_outs=(16, 32, 64, 96), max_gn_groups: int = 8, dropout_p=0.6):
        super().__init__()
        gn = lambda c: nn.GroupNorm(num_groups=_gn_groups(c, max_gn_groups), num_channels=c)

        self.conv1 = nn.Conv3d(input_channels, 32, kernel_size=3, stride=2, padding=1, bias=False)
        self.bn1   = gn(32)
        self.maxpool = nn.MaxPool3d(kernel_size=3, stride=2, padding=1)

        s1, s2, s3, s4 = stage_outs
        self.layer1 = self._make_layer(32, s1, blocks=1, stride=1, max_gn_groups=max_gn_groups)
        self.layer2 = self._make_layer(s1, s2, blocks=1, stride=2, max_gn_groups=max_gn_groups)
        self.layer3 = self._make_layer(s2, s3, blocks=1, stride=2, max_gn_groups=max_gn_groups)
        self.layer4 = self._make_layer(s3, s4, blocks=1, stride=2, max_gn_groups=max_gn_groups)

        self.avgpool = nn.AdaptiveAvgPool3d(1)
        self.dropout = nn.Dropout(dropout_p)
        self.fc1 = nn.Linear(s4, s4)
        self.fc2 = nn.Linear(s4, num_classes)

    def _make_layer(self, in_ch, out_ch, blocks, stride, max_gn_groups: int):
        layers = [ResidualBlock3D(in_ch, out_ch, stride=stride, max_gn_groups=max_gn_groups)]
        for _ in range(1, blocks):
            layers.append(ResidualBlock3D(out_ch, out_ch, stride=1, max_gn_groups=max_gn_groups))
        return nn.Sequential(*layers)

    def forward(self, x):
        x = F.relu(self.bn1(self.conv1(x)))
        x = self.maxpool(x)
        x = self.layer1(x); x = self.layer2(x); x = self.layer3(x); x = self.layer4(x)
        x = self.avgpool(x)
        x = x.view(x.size(0), -1)
        x = self.dropout(x)
        x = F.relu(self.fc1(x))
        return self.fc2(x)
    
# --- Helper functions for CT volume preprocessing ---
def standardize_ct_volume(volume, target_size=(128, 128, 64), mode='resize'):
    standardized = zoom(volume, [t/s for t, s in zip(target_size, volume.shape)], order=1)
    return standardized

def run_ai_classifier(ct_image_path, destination_path=None):
    BASE_DIR = os.path.dirname(os.path.abspath(__file__))
    MODEL_PATH = os.path.join(BASE_DIR, "final_resnet_model_complete_2_diseases.pth")

    try:
        checkpoint = torch.load(MODEL_PATH, map_location="cpu", weights_only=False)
    except Exception as e:
        print(f"Error loading checkpoint: {e}")
        return []

    num_classes = 2
    model = ResNet3D_Medical(input_channels=2, num_classes=num_classes)

    state_dict = checkpoint.get('model_state_dict', checkpoint)
    new_state_dict = {k.replace('module.', ''): v for k, v in state_dict.items()}
    model.load_state_dict(new_state_dict)
    model.eval()

    # Your existing diseases
    disease_labels = ["ASD", "VSD"]

    try:
        ct_volume = nib.load(ct_image_path).get_fdata()
        standardized_ct = standardize_ct_volume(ct_volume, target_size=(128, 128, 64))

        dummy_mask = np.zeros_like(standardized_ct)  # second channel placeholder
        input_array = np.stack([standardized_ct, dummy_mask], axis=0)
        input_tensor = torch.from_numpy(input_array).unsqueeze(0).float()
    except Exception as e:
        print(f"Error during 3D preprocessing: {e}")
        return []

    with torch.no_grad():
        print("Running model inference...")
        output = model(input_tensor)                    # logits [1, C]
        print("Model inference complete.")
        probs = torch.softmax(output, dim=1)[0]         # [C]

    # Build confidences for ALL diseases (plain floats for JSON safety)
    confidences = {label: float(probs[i].item()) for i, label in enumerate(disease_labels)}

    # Top-1 prediction (keeps your original behavior)
    idx = int(torch.argmax(probs).item())
    detected = [disease_labels[idx]]

    print(f"Detected disease(s): {', '.join(detected)}")
    print("Confidences:", {k: round(v, 4) for k, v in confidences.items()})

    # Write TXT (unchanged)
    if destination_path:
        with open(destination_path, 'w') as f:
            for disease in detected:
                f.write(f"{disease}\n")
        print(f"Results saved to {destination_path}")

        # Also write JSON next to the TXT (same stem, .json)
        base, _ = os.path.splitext(destination_path)
        json_path = base + ".json"
        payload = {
            "predicted": detected[0],
            "confidences": confidences,          # includes ASD and VSD
            "labels": disease_labels             # explicit list of diseases in the model
        }
        with open(json_path, "w") as jf:
            json.dump(payload, jf, indent=2)
        print(f"JSON confidences saved to {json_path}")

    return detected

