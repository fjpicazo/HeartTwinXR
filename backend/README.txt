---------------------------------
📁 Directory Overview
---------------------------------

backend/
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