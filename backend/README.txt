---------------------------------
📁 Directory Overview
---------------------------------

backend/
├─ api/                               # thin controllers/blueprints
│  ├─ uploads.py                      # POST /upload – receive .nii/.nii.gz
│  ├─ status.py                       # GET /jobs – return queued/running/done/error
│  ├─ results.py                      # GET /organs – stream mesh (e.g., heart.glb)
│  ├─ main.py                         # Flask app entry
│  ├─ pipeline.py                     # upload → segment → (mesh export)
│  ├─ cleanup.py                      # Dev utils to clear temp/runtime
│  └─ test_api.py                     # Local smoke tests for endpoints
│
├─ data/                              # Reference/sample data
│  ├─ heart_jpegs/                    # Example images (e.g. Normal/Sick)
│  ├─ heart_niigz/                    # Example NIfTI volumes
│  └─ totalSegmentator_*/             # Sample case folders
│
├─ models/                            # Trained or preloaded AI models
│  ├─ totalSegmentator.pt             # TotalSegmentator model weights
│  └─ heart_classifier.pt             # (future) CHD classifier weights
│
├─ obj/                               # Sample meshes
│  ├─ heart/                          # Heart meshes (CHD/Normal examples)
│  └─ totalSegmentator/               # Other mesh assets if present
│
├─ resources/                         # Notebooks, scripts, and label assets
│  ├─ labels/                         # label maps
│  ├─ bodySeg.ipynb                   # Full-body segmentation notebook
│  ├─ heartSeg.ipynb                  # Heart segmentation notebook
│  └─ OriginalCtScanToObj.py          # Helper conversion script
│
├─ services/                          # Prototypes/glue
│  ├─ userInteraction/                
│  ├─ heartBuddy.py                    
│  └─ testChatBot.py                  
│
├─ .env                               # Environment variables (not committed)
├─ app.py                             # App entry
└─ README.md                          # Project overview & usage

---------------------------------
🧭 UV Mapping Integration (Aorta)
---------------------------------

- Offline UV transfer now runs inside `MedicalImagingPipeline.generate_mesh_from_segmentation` after Taubin smoothing and before export. The code maps patient-specific aorta meshes to the canonical `uvAorta.obj` template bundled with the repo (or the path supplied via `AORTA_TEMPLATE_PATH`).
- Transfer flow: align patient ↔ template using PCA (rigid + optional scale), project vertices to the template surface (rtree/ckdtree when available, otherwise a pure NumPy fallback), barycentrically copy UV0, and fall back to cylindrical unwrap for outliers. Parameters (normal retry bias, max projection error, padding, etc.) are logged once per pipeline instance for reproducibility.
- Fallback vertices receive Laplacian relaxation constrained to their neighbours to avoid abrupt texel jumps, and final UVs are clamped to `[0−ε, 1+ε]` for mip-safe padding. OBJ and GLB exports share the same UV0.
- Extend/tune by passing custom `UVTransferSettings` or template path overrides into `MedicalImagingPipeline`. Adding new organs only requires populating `_uv_template_paths` and optionally tweaking settings per organ.
