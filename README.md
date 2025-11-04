# 🫀 Senior Design Project: AI-Driven Digital Twins for CHD
A cross-platform toolkit for turning volumetric CT scans into interactive, patient-specific heart visualizations. The repository combines medical image processing, machine learning classifiers, and a Unity-based PC/VR experience.

**What you get**
- `CT_Uploader_App`: desktop pipeline that classifies a NIfTI scan, segments it with TotalSegmentator, and exports meshes plus volume textures ready for Unity.
- `unity`: the Heart Buddy viewer featuring organ libraries, slicing tools, onboarding, VR/desktop switching, and LLM-assisted guidance.
- `backend/api`: FastAPI service that exposes the segmentation pipeline for remote or asynchronous processing.
- Reference datasets, classifier weights, and feature-specific docs to help integrate new cases quickly.

## Repository Layout
```text
Senior-Design-Project/
├── CT_Project/             # Windows build of the Unity viewer (Heart Buddy)
├── CT_Uploader_App/        # Python GUI for classification + segmentation + export
├── Editor_CT_Models/       # Sample/working models consumed by the Unity editor
├── backend/                # FastAPI service + reusable imaging pipeline
├── otherDocs/              # Focused documentation (onboarding, VR UI, diagrams)
├── unity/                  # Unity 6.0 project for PC/VR
├── requirements.txt        # Research / notebook environment (optional)
└── README.md
```

## Prerequisites
- **Python 3.10+** with `pip`; a CUDA-capable GPU drastically reduces TotalSegmentator runtime.
- **Unity 6000.0.51f1** (a.k.a. Unity 6 LTS) with the Windows and XR modules if you plan to run VR.
- **TotalSegmentator CLI** and its model weights. Install via `pip install TotalSegmentator` and follow the [TotalSegmentator docs](https://github.com/wasserth/TotalSegmentator) for platform-specific dependencies.
- **xatlas** (for mesh unwrapping) and `torch`, `nibabel`, `scikit-image`, `trimesh` for the Python exporters.
- Optional: `uvicorn` and `fastapi` if you will run the backend service.

## Quick Start Workflows

Clone the repository and choose the workflow that fits your needs:

```bash
git clone <repo-url>
cd Senior-Design-Project
```

### 1. Process CT Scans with the Desktop Uploader

```bash
cd CT_Uploader_App
python -m venv .venv
source .venv/bin/activate  # Windows: .venv\Scripts\activate
pip install --upgrade pip
pip install -r requirements.txt
pip install TotalSegmentator xatlas torch   # install GPU-accelerated wheels where possible
```

1. Launch the GUI with `python gui.py`.
2. Choose a `.nii` or `.nii.gz` scan. The app classifies the case (healthy vs. CHD, ASD/VSD) and runs either **Heart** or **Total** segmentation.
3. Results are exported to `CT_Project/Build_CT_Models/<case_name>/`:
   - One OBJ per segmented structure.
   - `classifier_results.json` summarising the ML predictions.
   - Optional `ct_volume.bytes` + `ct_volume.json` for volumetric rendering.
4. Use **Launch Heart Buddy** to open the packaged viewer (`CT_Project/My project.exe`) with the newly exported data.

> Tip: Copy the generated case folder into `Editor_CT_Models/` when working in the Unity editor so the runtime loader can pick it up instantly.

### 2. Visualise and Interact in Unity (PC & VR)

1. Install Unity `6000.0.51f1` and open the project at `unity/`.
2. Ensure your exported case exists in either:
   - `Editor_CT_Models/<case_name>/` (for editor play mode), or
   - `CT_Project/Build_CT_Models/<case_name>/` (for packaged builds).
3. Enter Play mode. `RuntimeCtScanLoader` scans those folders, builds an organ library, and spawns meshes on demand.
4. Use the in-app UI:
   - **Organ Library** toggles full organs or individual segments.
   - **Slicing & Opacity** tools adjust visibility.
   - **Results Panel** reads `classifier_results.json`.
   - **Onboarding Tutorial** appears for first-time users; customise it via `otherDocs/OnboardingTutorial.md`.
5. Switch between desktop and VR with `InputAndPlayerSwitcher`. The VR UI tweaks are documented in `otherDocs/VRUIIntegration.md`.

### 3. Automate with the Backend API (optional)

```bash
cd backend
python -m venv .venv
source .venv/bin/activate
pip install fastapi uvicorn[standard] nibabel numpy scikit-image trimesh torch xatlas TotalSegmentator
```

Start the service:

```bash
uvicorn api.main:app --reload
```

Key endpoints:

- `POST /upload-scan` – upload a NIfTI file (`organ=heart` or `multi_organ=true`) and enqueue processing.
- `GET /status/{job_id}` – track progress (`queued`, `processing`, `completed`, etc.).
- `GET /download/{job_id}` – download the generated mesh or folder when complete.
- `GET /jobs` – list in-flight jobs; `DELETE /jobs/{job_id}` removes cached artifacts.
- `GET /health` – lightweight readiness probe.

The API reuses the same `MedicalImagingPipeline` class as the GUI. If TotalSegmentator is missing it falls back to deterministic mock segmentations so you can test Unity integration without heavyweight installs.

## How the Pieces Fit Together

1. **Acquire CT scan** (`.nii`/`.nii.gz`).
2. **Run processing** (desktop GUI or backend API) to classify, segment, smooth, and export meshes + metadata.
3. **Drop exports into the Unity data folder** (`Editor_CT_Models` for play mode, `Build_CT_Models` for packaged builds).
4. **Launch Heart Buddy** in the editor or via the packaged `.exe`. Runtime managers load the assets, present onboarding, and expose analysis tools.
5. **Iterate**: adjust segmentation settings, rerun exports, and refresh the Unity session to validate new data.

## Reference Data & Model Sources

- **Segmentation dataset**: [Zenodo TotalSegmentator CT dataset](https://zenodo.org/records/10047292) (download full zip or individual cases).
- **Segmentation weights**: [MONAI whole-body CT model](https://huggingface.co/MONAI/wholeBody_ct_segmentation/tree/0.2.6) – download `model.pt`.
- **TotalSegmentator project**: [GitHub repository](https://github.com/wasserth/TotalSegmentator) – installation guides and organ label definitions.

## Additional Documentation

- `otherDocs/OnboardingTutorial.md` – enable and customise the first-time user walkthrough.
- `otherDocs/VRUIIntegration.md` – keep UI canvases readable in both desktop and VR modes.
- `backend/README.txt` – detailed breakdown of the API package layout.
- Unity scripts contain inline comments that describe runtime behaviour (organ library, slicing system, onboarding, LLM board).

Have ideas or discover issues? Open a ticket with reproduction steps, exported assets (if shareable), and the Unity editor log so we can iterate quickly.
