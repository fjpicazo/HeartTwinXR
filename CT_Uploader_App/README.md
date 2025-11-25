# CT Uploader App

A Python GUI application for processing CT scans (DICOM or NIfTI format) and generating 3D models for VR visualization.

## Features

- DICOM to NIfTI conversion
- Heart and full-body segmentation
- AI-powered heart defect classification
- 3D mesh generation for Unity

## Installation

1. **Install Python dependencies**:
   ```bash
   pip install -r requirements.txt
   ```

## Usage

### Running the Application

```bash
python gui.py
```

### Basic Workflow

1. **Select Segmentation Mode**:
   - **Heart Segmentation**: Processes heart chambers with AI classification
   - **Total Segmentation**: Processes all organs in the body

2. **Upload CT Scan**:
   - Click "Browse .nii.gz File" for NIfTI files
   - Click "Browse DICOM Folder" for DICOM files

3. **Wait for Processing**: The application will automatically:
   - Convert DICOM to NIfTI (if needed)
   - Segment the CT scan
   - Run AI classification (Heart mode only)
   - Generate 3D meshes and volume textures

4. **Output**: Files are saved to `../CT_Project/Build_CT_Models/[case_name]/`

### Output Files

**Heart Segmentation Mode**:
- Heart chamber OBJ files (atria, ventricles, myocardium, aorta, pulmonary artery)
- `ct_volume.bytes` - 3D volume texture
- `ct_volume.json` - Volume metadata
- `classifier_results.json` - AI classification results

**Total Segmentation Mode**:
- Multiple organ OBJ files (90+ organs)
- `ct_volume.bytes` and `ct_volume.json`

## Troubleshooting

### "dcm2niix not found" Error
- Reinstall: `pip install -r requirements.txt`

### Import Errors
- Install missing packages: `pip install -r requirements.txt`

### Model File Not Found
- Ensure model files are present in the correct directories (see Installation)

### Processing Takes Too Long
- Normal: Processing can take 5-30 minutes depending on scan size
- Use "Heart Segmentation" mode for faster processing
- Ensure sufficient RAM (8GB+ recommended)

### Memory Errors
- Close other applications
- Process one scan at a time
- Use smaller CT scans if possible

## File Structure

```
CT_Uploader_App/
├── gui.py                          # Main GUI application
├── bodySegmentator.py              # Segmentation and mesh generation
├── requirements.txt                # Python dependencies
├── HealthyVsSickClassifier/       # Heart health classification
├── AIClassifier/                   # ASD/VSD classification
└── models/                         # AI model files
```
