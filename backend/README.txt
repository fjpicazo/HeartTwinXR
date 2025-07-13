===========================
🧠 BACKEND STRUCTURE GUIDE
===========================

This backend powers the AI pipeline for our heart segmentation and classification project.

---------------------------------
📁 Directory Overview
---------------------------------

backend/
│
├── datasets/                 # Stores input datasets (not pushed in full to GitHub)
│   ├── body/                 # TotalSegmentator-compatible body dataset
│   └── heart/                # Custom heart dataset
│       ├── Sick/             # Contains sample directories with defect CT scans
│       └── Normal/           # Contains sample directories with healthy CT scans
│
├── models/                   # Trained or preloaded AI models
│   └── totalSegmentator.pt   # TotalSegmentator model weights (compressed)
│
├── objs/                     # Output .obj files from segmentation
│   ├── body/                 # Full-body structure outputs
│   └── heart/                # Heart-specific structure outputs
│
├── server.py                 # Main orchestrator that integrates segmentation, classification, and conversion
├── bodySeg.ipynb             # Notebook for full-body segmentation logic
├── heartSeg.py               # Script for heart-only segmentation logic
├── README.txt                # This file
