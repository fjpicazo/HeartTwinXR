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