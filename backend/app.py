from flask import Flask, request, send_from_directory, jsonify
from pathlib import Path
import shutil, subprocess, uuid, zipfile
import nibabel as nib
import numpy as np
from skimage import measure
from anatomyLabels.anatomyLabels import Labels

app = Flask(__name__)

BASE = Path("outputs")
BASE.mkdir(exist_ok=True)

@app.route("/segment", methods=["POST"])
def segment():
    job_id = str(uuid.uuid4())
    job_dir = BASE / job_id
    job_dir.mkdir()

    # Save uploaded files 
    file = request.files['file']
    file_path = job_dir / file.filename
    file.save(file_path)

    # Unzip if needed
    if file_path.suffix.lower() == ".zip":
        with zipfile.ZipFile(file_path, 'r') as zip_ref:
            zip_ref.extractall(job_dir)
        input_path = job_dir
    else:
        input_path = file_path

    # Run TotalSegmentator
    seg_dir = job_dir / "segmentation"
    subprocess.run([
        "TotalSegmentator",
        "-i", str(input_path),
        "-o", str(seg_dir)
    ], check=True)

    # Create meshes folder
    meshes_dir = job_dir / "meshes"
    meshes_dir.mkdir()

    mesh_urls = {}

    # Loop through label mapping
    for label_id, name in Labels.items():
        nifti_path = seg_dir / f"{name}.nii.gz"
        if nifti_path.exists():
            nii = nib.load(str(nifti_path))
            arr = nii.get_fdata()
            if arr.max() > 0:
                verts, faces, _, _ = measure.marching_cubes(arr, level=0.5, spacing=nii.header.get_zooms())
                obj_path = meshes_dir / f"{name}.obj"
                with open(obj_path, "w") as f:
                    for v in verts:
                        f.write(f"v {v[0]} {v[1]} {v[2]}\n")
                    for face in faces:
                        f.write(f"f {face[0]+1} {face[1]+1} {face[2]+1}\n")
                mesh_urls[name] = f"/meshes/{job_id}/{name}.obj"

    return jsonify({"job_id": job_id, "meshes": mesh_urls})

@app.route("/meshes/<job_id>/<filename>")
def serve_mesh(job_id, filename):
    mesh_dir = BASE / job_id / "meshes"
    return send_from_directory(mesh_dir, filename)

if __name__ == "__main__":
    app.run(host="0.0.0.0", port=5000)