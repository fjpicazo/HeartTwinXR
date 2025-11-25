# EdTech 2025 AI Heart Defects Project

An educational VR application for visualizing and understanding congenital heart defects using AI-powered CT scan analysis.

## Overview

This project combines medical imaging, AI classification, and VR visualization to create an interactive educational tool for studying congenital heart defects. The system processes CT scans to identify heart conditions and generates 3D models for immersive VR exploration.

**For Specific Design reasoning and architecture please look through section 23 and 24 specifically in our final senior design document


## Training Data
We utilized this training dataset for our classifier
https://www.kaggle.com/datasets/xiaoweixumedicalai/imagechd?resource=download&select=ImageCHD_dataset.change2zip

## Project Structure

```
├── CT_Uploader_App/          # GUI application for processing CT scans
│   ├── gui.py                 # Main GUI interface
│   ├── bodySegmentator.py    # CT segmentation and mesh generation
│   ├── HealthyVsSickClassifier/  # Heart health classification
│   ├── AIClassifier/          # ASD/VSD defect classification
│   └── models/                # AI model files
│
├── backend/                   # Backend services
│   └── services/              # HeartBuddy API (AI assistant)
│
├── unity/                     # Unity VR project source
│   └── Assets/                # Unity assets and scripts
│
├── CT_Project/                # Built Unity application
│   └── Build_CT_Models/       # Generated 3D models from CT scans
│
├── data/                      # Training and test data
│   └── totalSegmentator/      # Segmentation datasets
│
└── Editor_CT_Models/          # Sample CT model outputs
```

## Components

### 1. CT Uploader App
A Python GUI application that processes CT scans (DICOM or NIfTI format) and generates 3D models. Features include:
- DICOM to NIfTI conversion
- Heart and full-body segmentation
- AI-powered heart defect classification
- 3D mesh generation for Unity import

**📖 [Detailed Documentation](CT_Uploader_App/README.md)**

### 2. HeartBuddy API
A Flask-based REST API that provides an AI assistant for answering questions about heart anatomy and congenital defects. Uses Google's Gemini AI model.

**Location:** `backend/services/heartBuddyAPI.py`

### 3. Unity VR Application
A virtual reality application built in Unity that visualizes 3D heart models and provides an interactive learning environment.

**Location:** `unity/` (source) and `CT_Project/` (built executable)

## Prerequisites

#### CT Uploader App
- See [CT_Uploader_App/README.md](CT_Uploader_App/README.md) for detailed setup
- Requires: Python dependencies (including dcm2niix), AI model files

#### HeartBuddy API
- Flask web framework
- Google Generative AI API key
- See `backend/services/requirements.txt` for dependencies

## Initial Setup

### Configuring Google API Key in Unity

To enable the HeartBuddy AI assistant in the Unity VR application:

1. **Open Unity Project**:
   - Open our Unity Project in Unity Editor

2. **Locate LLM Manager**:
   - In the Unity Hierarchy, find the GameObject with the `LLMManager` component
   - Or search for "LLM Manager" in the Project window

3. **Configure API Key**:
   - Select the LLM Manager GameObject
   - In the Inspector panel, find the "Gemini API Key" field
   - Enter your Google Generative AI API key

4. **Save the Scene**:
   - Save the scene to persist the API key configuration
   - Rebuild the Unity application if needed

**Getting a Google API Key**:
- Visit [Google AI Studio](https://makersuite.google.com/app/apikey)
- Create a new API key
- Copy and paste it into the LLM Manager's Gemini API Key field

### Building and Updating the Unity Application

#### Updating the Windows EXE Version

To update the Windows executable (`My project.exe`):

1. **Open Unity Project**:
   - Open the Unity project from the `unity/` folder in Unity Editor

2. **Configure Build Settings**:
   - Go to **File → Build Settings**
   - Select **PC, Mac & Linux Standalone** platform
   - Choose **Windows** as the target platform

3. **Set Build Location**:
   - Click **Browse** and navigate to the `CT_Project/` folder
   - **Important**: The build must be done in the `CT_Project/` folder to maintain proper file paths and structure

4. **Build the Application**:
   - Click **Build** (or **Build and Run** to test immediately)
   - The new `My project.exe` will be created in `CT_Project/`

#### Building Quest Standalone APK

To create an APK for Oculus Quest (Android):

1. **Open Unity Project**:
   - Open the Unity project from the `unity/` folder in Unity Editor

2. **Switch to Android Platform**:
   - Go to **File → Build Settings**
   - Select **Android** platform
   - Click **Switch Platform** (if not already on Android)

3. **Configure Android Build Settings**:
   - Set **Build System** to **Gradle** (recommended)
   - Configure **Player Settings**:
     - Set **Package Name** (e.g., `com.UnityTechnologies.com.unity.template.urpblank`)
     - Set **Minimum API Level** to Android 7.0 (API level 24) or higher
     - Configure **XR Settings** for Oculus Quest

4. **Build APK**:
   - Click **Build** (or **Build and Run** to install directly)
   - Choose a location to save the APK file
   - The APK will be generated and can be installed on Quest devices

5. **Install on Quest**:
   - Transfer the APK to your Quest via ADB:
     ```bash
     adb install path/to/your/app.apk
     ```
   - Or use SideQuest or Oculus Developer Hub to install


### Setting Up Models on VR Headset

To get CT models onto your VR headset for viewing in the "My Models" section:

1. **Enable USB Debugging** on your VR headset:
   - Go to Settings → Developer Options → Enable USB Debugging
   - Connect your headset to your computer via USB

2. **Install ADB** (Android Debug Bridge) if not already installed:
   - **Windows**: Download from [Android Developer site](https://developer.android.com/studio/releases/platform-tools)
   - **macOS**: `brew install android-platform-tools`
   - **Linux**: `sudo apt-get install android-tools-adb`

3. **Verify ADB connection**:
   ```bash
   adb devices
   ```
   You should see your device listed. If prompted on the headset, allow USB debugging.

4. **Push models to the headset**:
   ```bash
   adb push "path/to/CT_Project/Build_CT_Models" "/sdcard/Android/data/com.UnityTechnologies.com.unity.template.urpblank/files/Android_CT_Models/"
   ```
   
   **Example** (if running from project root):
   ```bash
   adb push "CT_Project/Build_CT_Models" "/sdcard/Android/data/com.UnityTechnologies.com.unity.template.urpblank/files/Android_CT_Models/"
   ```

   This will copy all processed CT models to the headset's storage, making them available in the Unity VR application's "My Models" section.



## Quick Start

### Running the CT Uploader App

1. Navigate to the CT Uploader App directory:
   ```bash
   cd CT_Uploader_App
   ```

2. Install dependencies:
   ```bash
   pip install -r requirements.txt
   ```

3. Run the GUI:
   ```bash
   python gui.py
   ```

4. Select a CT scan (DICOM folder or NIfTI file) and choose segmentation mode

5. Processed models will be saved to `CT_Project/Build_CT_Models/`

**📖 For detailed instructions, see [CT_Uploader_App/README.md](CT_Uploader_App/README.md)**

### Running HeartBuddy API

1. Navigate to the backend services directory:
   ```bash
   cd backend/services
   ```

2. Install dependencies:
   ```bash
   pip install -r requirements.txt
   ```

3. Run the Flask server:
   ```bash
   python heartBuddyAPI.py
   ```
OR 
3. put the right path to the EXE in the unity LLM Manager section for API Path
4. The API will be available at `http://localhost:5000`

### Running the Unity VR Application

1. Launch the Unity executable:
   CT_Project/My project.exe




## Workflow

1. **Process CT Scan**: Use CT Uploader App to convert and segment CT scans
2. **Generate Models**: 3D meshes are automatically created and saved
3. **Visualize in VR**: Launch Unity application to explore the 3D heart models
4. **Ask Questions**: Use HeartBuddy API (integrated in Unity) to learn about heart anatomy

## Output Locations

- **Processed CT Models**: `CT_Project/Build_CT_Models/[case_name]/`


### CT Uploader App Issues
- See [CT_Uploader_App/README.md](CT_Uploader_App/README.md) for detailed troubleshooting

### HeartBuddy API Issues
- Check that Flask port 5000 is not in use
- Verify internet connection for API calls

### Unity Application Issues
- Ensure processed models exist in `CT_Project/Build_CT_Models/`
- Check Unity console for import errors
- Verify VR headset is connected (if using VR)


