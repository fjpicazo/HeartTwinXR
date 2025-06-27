# 🫀 CT Scan to 3D Model Converter

This tool takes a medical CT scan in NIfTI format (`ct.nii.gz`) and converts it into a 3D `.obj` file using a pretrained AI segmentation model and the marching cubes algorithm.

---

## 📂 Directory Structure
project/
│
├── input/ # Place your ct.nii.gz file here
├── obj/ # Output folder for generated .obj files
├── model/ # (Optional) Folder containing pretrained model files
├── main.py # Main script for processing
├── labels.py # Stores all segmentation labels for naming objects
└── README.md # You are here

---

## 🚀 How to Use

1. **Place your CT scan in the `input/` folder.**  
   - It **must** be named: `ct.nii.gz`.

2. **Run the CT_to_OBJ_Converter:**

3.The 3D model will be generated in the obj/ folder as one or more .obj files.

