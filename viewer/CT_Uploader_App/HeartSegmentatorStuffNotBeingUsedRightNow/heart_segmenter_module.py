
import os
import nibabel as nib
import numpy as np
from skimage import measure
import trimesh

# Label map of interest (can be modified)
LABELS_TO_EXPORT = {
    1: "left_ventricle",
    2: "right_ventricle",
    3: "left_atrium",
    4: "right_atrium",
    5: "myocardium",
    6: "aorta",
    7: "pulmonary_artery"
}

def convert_nifti_to_obj(label_path, export_dir):
    os.makedirs(export_dir, exist_ok=True)
    volume = nib.load(label_path).get_fdata()
    exported_files = []

    for label_val, label_name in LABELS_TO_EXPORT.items():
        binary_volume = (volume == label_val).astype(np.uint8)
        if np.sum(binary_volume) == 0:
            continue

        verts, faces, _, _ = measure.marching_cubes(binary_volume, level=0)
        mesh = trimesh.Trimesh(vertices=verts, faces=faces)
        mesh_path = os.path.join(export_dir, f"{label_name}.obj")
        mesh.export(mesh_path)
        exported_files.append(mesh_path)

    return exported_files

 