# 🫀 Senior Design Project: AI-Driven Digital Twins for CHD
A project to develop noninvasive, patient-specific heart models for congenital heart defect (CHD) treatment planning using AI and 3D visualization.

## 🧠 Model Info

### Dataset and TotalSegmentator
- GitHub: [TotalSegmentator](https://github.com/wasserth/TotalSegmentator)
- CT Scan Dataset: [Zenodo Dataset (Download .zip or subset)](https://zenodo.org/records/10047292)

### Pretrained Model (MONAI)
- Model Zoo: [MONAI Model Zoo](https://monai.io/model-zoo.html#/model/wholeBody_ct_segmentation)
- Hugging Face: [Download model.pt here](https://huggingface.co/MONAI/wholeBody_ct_segmentation/tree/0.2.6)
  - Go to **Models/** folder
  - Download **`model.pt`** (recommended over low-res version)


## ⚙️ Google Colab: TotalSegmentator Example

- Colab Notebook: [Open here](https://colab.research.google.com/drive/1Jd1I6irKIeIFXMllwD6SkN3PP_DOA1OG?usp=sharing)
- Function:
  - Loads CT scan data
  - Segments full-body structures using `model.pt`
  - Converts segmentations into `.obj` files for Unity

## 🧪 Project Folder Structure

```bash
SENIOR-DESIGN-PROJECT/
│
├── model/
│   ├── data/                  # CT scan input and processed data
│   │   └── obj/               # Exported 3D models (.obj)
│   ├── model.pt               # MONAI pretrained model
│   ├── requirements.txt       # Python dependencies
│   └── server.py              # Python pipeline (give/fetch requests to Unity)
│
├── unity/                     # Unity project (visualization, VR interface)
│   └── (Unity folders)
│
├── README.md
└── .gitignore