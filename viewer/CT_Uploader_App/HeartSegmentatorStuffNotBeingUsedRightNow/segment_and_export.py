import nibabel as nib
import numpy as np
from skimage import measure
import trimesh
import os

LABELS = {
    1: "left_ventricle",
    2: "right_ventricle",
    3: "left_atrium",
    4: "right_atrium",
    5: "myocardium",
    6: "aorta",
    7: "pulmonary_artery"
}

def convert_nifti_to_obj(nifti_path):
    volume = nib.load(nifti_path).get_fdata()
    output_dir = os.path.join("..", "shared_output")
    os.makedirs(output_dir, exist_ok=True)

    for label_val, label_name in LABELS.items():
        binary_volume = (volume == label_val).astype(np.uint8)
        if np.sum(binary_volume) == 0:
            continue

        verts, faces, _, _ = measure.marching_cubes(binary_volume, level=0)
        mesh = trimesh.Trimesh(vertices=verts, faces=faces)
        mesh_path = os.path.join(output_dir, f"{label_name}.obj")
        mesh.export(mesh_path)
        print(f"✅ Exported: {mesh_path}")
