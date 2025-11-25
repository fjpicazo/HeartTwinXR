# Assets Folder Structure

This README explains the main organization of the Assets folder for this Unity VR/XR heart visualization project.

## Main Directories

### Scripts/
Contains all C# scripts organized by functionality:

- **CTModelSpawning/** - Handles loading and spawning CT scan models at runtime
  - CTObjectManager.cs - Main coordinator for CT object lifecycle, manages registry, groups, and spawning
  - CTObjectSpawner.cs - Handles object instantiation and setup for CT objects
  - CTObjectRegistry.cs - Tracks all spawned CT objects by ID
  - CTGroupManager.cs - Manages organ groups and parent objects for organizing CT models
  - RuntimeCtScanLoader.cs - Loads CT scan .obj files from external folders at runtime, builds dynamic organ library from subfolders
  - CTObjectUtils.cs - Utility functions for CT object operations
  - MeshBoundsCalculator.cs - Calculates mesh bounds for positioning

- **HeartBeat/** - Controls heartbeat animation effects
  - HeartBeatController.cs - Global controller for heartbeat animations, manages BPM and intensity per organ type (atria, ventricles, arteries)
  - HeartBeatPart.cs - Individual component that animates a heart part with pulsing scale effects

- **LLM/** - Large Language Model integration for Q&A functionality
  - LLMManager.cs - Main manager that communicates with Flask backend API and Gemini API for Q&A responses
  - LLMBoardManager.cs - Manages the LLM board UI panel in the scene
  - LLMBoardUI.cs - Handles UI updates and display of LLM responses
  - LLMInputHandler.cs - Processes user input for LLM queries
  - AudioRecordingManager.cs - Handles audio recording for voice input to LLM
  - LLMClickable.cs - Makes objects clickable to trigger LLM queries
  - LLMBoardCloser.cs - Handles closing/dismissing the LLM board

- **MaterialScripts/** - Material management and CT scan visualization materials
  - MaterialManager.cs - Main manager that switches between material modes (Original, ColorMode, CTScan)
  - CTMaterialLibrary.cs - Library of materials for CT scan visualization
  - ColorMaterialLibrary.cs - Library of color-coded materials for organ identification
  - CTMDataMaterialLibrary.cs - Material library for CT data visualization
  - CT3DMaterialApplicator.cs - Applies 3D materials to CT objects
  - CTVisualTag.cs - Tags objects with visual metadata for material application
  - Windowing_UI_Controller.cs - Controls CT scan windowing (contrast/brightness adjustments)
  - VolumeProjector3D_Local.shader - Custom shader for 3D volume projection

- **Onboarding/** - Tutorial and onboarding sequence management
  - OnboardingTutorialManager.cs - Main manager that displays tutorial sequences, supports both PC and VR modes with different sequences
  - OnboardingSequence.cs - ScriptableObject that defines tutorial step content and flow

- **SlicingSystem/** - System for slicing/cutting the 3D heart model
  - SlicerManager.cs - Main slicing controller, handles two-click slicing workflow (mark first point, then slice), uses EzySlice library, prevents slicing during heartbeat animations
  - SlicerHistory.cs - Tracks slice history for undo/redo functionality
  - DisabledBySlice.cs - Component that disables objects when they are sliced
  - MeshSimplificationHelper.cs - Simplifies meshes after slicing for performance

- **UI/** - User interface scripts
  - **OpacityMenu/** - Opacity control UI
    - OpacityUIManager.cs - Manages opacity sliders and controls for CT objects
    - CTRowHolder.cs - Holds UI rows for CT object opacity controls
    - SubMenuToggle.cs - Handles expandable sub-menus in opacity UI
  - **Organlibrary/** - Organ library UI and data structures
    - OrganLibraryManager.cs - Main manager for organ library UI, populates buttons and handles organ selection
    - OrganLibraryData.cs - ScriptableObject that holds the organ library structure
    - OrganGroupData.cs - Data structure for organ groups
    - OrganPartData.cs - Data structure for individual organ parts
    - OrganDataReference.cs - References to organ data assets
    - AssetPathUtils.cs - Utility functions for asset path resolution
  - ToastNotificationController.cs - Displays toast notifications to the user
  - ToastNotificationSmokeTest.cs - Test script for toast notifications
  - ResetManager.cs - Resets all CT object transforms, opacity, and zoom to default values
  - ZoomManager.cs - Controls zoom/scale slider for the CT model
  - ResultPanelUI.cs - UI for displaying results panel
  - ResultsManager.cs - Manages results display and data
  - OrganHoverTooltip.cs - Shows tooltips when hovering over organs

- **Utilities/** - Helper utilities
  - StreamingAssetExtractor.cs - Extracts and manages streaming assets at runtime

- **VR_Or_PC_Player_Controls/** - Input handling for both VR and desktop PC modes
  - InputAndPlayerSwitcher.cs - Switches between VR and PC input modes
  - NewInputPlayerController.cs - New input system player controller
  - PlayerInputActions.cs - Generated input actions class
  - PlayerInputActions.inputactions - Input action definitions
  - CameraProxy.cs - Provides camera reference abstraction for VR/PC
  - CanvasCameraAssigner.cs - Assigns cameras to canvases for proper rendering
  - DesktopGrabberManager.cs - Handles desktop mouse/keyboard grabbing interactions
  - MaintainGrabOffset.cs - Maintains grab offset when objects are grabbed

### Scenes/
Unity scene files:
- SampleScene.unity - Default test scene

### Resources/
Runtime-loadable assets:
- **Materials/** - Material definitions for CT scans and heart parts
- **Onboarding/** - Onboarding configuration assets
- **Prefab/** - Additional prefabs organized by feature (CT Scan Components, LLM panels, Organ Library, etc.)

### CT_Model/
Original CT scan model files, any .obj files put into here will automatically be spawned in and have the correct ct components be applied through our editor script, use ful if you are trying to make prefabs to put in organ library

### Data/
Contains OrganLibrary scriptable object data assets

### StreamingAssets/
Runtime-accessible assets:
- **OrganLibrary/** - Organ model files (.obj) and metadata that can be loaded at runtime

### Textures/
Texture files organized by organ:
- AortaFlesh, LeftAtrium, RightAtrium, RightVentricle, standardFlesh

### Editor/
Editor scripts for Unity Editor functionality:
- AutoAssignToCtScan.cs - Auto-assignment tool
- OrganGroupDataEditor.cs - Custom editor for organ group data
- SplitObjMeshes.cs - Mesh splitting utility

### Settings/
Unity project settings:
- Render pipeline assets (PC and Mobile)
- Volume profiles
- Build profiles

### XR/ and XRI/
XR Interaction Toolkit configuration and settings

### ThirdPartyPackages/
Third-party Unity packages and libraries

### TextMesh Pro/
TextMesh Pro package assets (fonts, shaders, resources)

### Samples/
Sample assets from Unity packages (XR Interaction Toolkit samples)


