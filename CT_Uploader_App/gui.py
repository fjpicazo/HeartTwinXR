import os, threading, tkinter as tk
from tkinter import filedialog, messagebox
import multiprocessing, subprocess, time, shutil
import sys # Added for path helper

if __name__ == "__main__":
    multiprocessing.freeze_support()

APP_TITLE = "CT Uploader App"

# --------------------------------------------------------------
#  Path helpers
# --------------------------------------------------------------
def get_repo_root():
    # Use sys.executable if frozen (e.g., PyInstaller)
    if getattr(sys, 'frozen', False):
        here = os.path.dirname(sys.executable)
    else:
        here = os.path.dirname(os.path.abspath(__file__))
    return os.path.abspath(os.path.join(here, ".."))

def get_exe_path():
    return os.path.join(get_repo_root(), "CT_Project", "My project.exe")

def get_export_folder(case_name):
    return os.path.join(get_repo_root(), "CT_Project", "Build_CT_Models", case_name)

def clear_export_folder(export_folder):
    """Clear all files in the export folder to ensure a clean slate before processing"""
    if not os.path.exists(export_folder):
        return
    
    print("🧹 Clearing all files in export folder...")
    cleared_count = 0
    for item in os.listdir(export_folder):
        item_path = os.path.join(export_folder, item)
        try:
            if os.path.isfile(item_path):
                os.remove(item_path)
                cleared_count += 1
            elif os.path.isdir(item_path):
                shutil.rmtree(item_path)
                cleared_count += 1
        except Exception as e:
            print(f"⚠️ Could not delete {item}: {e}")
    
    if cleared_count > 0:
        print(f"✅ Cleared {cleared_count} item(s) from export folder")


# --------------------------------------------------------------
#  DICOM Conversion
# --------------------------------------------------------------
def run_dcm2niix(dicom_folder, output_folder):
    """
    Runs dcm2niix to convert a folder of DICOMs to a single NIfTI file.
    Uses -x i to prevent re-orientation, matching original script's expected layout.
    
    Returns the path to the created .nii.gz file.
    """
    print(f"🧠 Running dcm2niix on: {dicom_folder}")
    
    # Use a consistent filename based on your previous logs
    output_filename = "converted_scan"
    
    # dcm2niix command:
    # -o : output directory
    # -f : filename format
    # -z y : compress output (gzip)
    # -b n : do not create BIDS sidecar
    # -ba n : do not anonymize BIDS
    # -x i : ignore re-orientation (THE FIX)
    cmd = [
        "dcm2niix",
        "-o", output_folder,
        "-f", output_filename,
        "-z", "y",
        "-b", "n",
        "-ba", "n",
        "-x", "i",  # --- THIS IS THE FIX: Ignore re-orientation ---
        dicom_folder
    ]
    
    # Hide console window on Windows
    subprocess_kwargs = {
        'check': True,
        'capture_output': True,
        'text': True
    }
    if os.name == 'nt':
        subprocess_kwargs['creationflags'] = subprocess.CREATE_NO_WINDOW

    try:
        result = subprocess.run(cmd, **subprocess_kwargs)
        print("✅ dcm2niix stdout:", result.stdout)
        if result.stderr:
            print("⚠️ dcm2niix stderr:", result.stderr)
            
    except FileNotFoundError:
        print("❌ ERROR: dcm2niix not found.")
        raise Exception("dcm2niix not found. Please ensure it is installed and in your system's PATH.")
    except subprocess.CalledProcessError as e:
        print(f"❌ ERROR: dcm2niix failed with code {e.returncode}.")
        print("dcm2niix stderr:", e.stderr)
        raise Exception(f"dcm2niix failed:\n{e.stderr}")
    except Exception as e:
        raise Exception(f"An unexpected error occurred during DICOM conversion: {e}")

    # Find the created NIfTI file. dcm2niix might add suffixes.
    nifti_files = [f for f in os.listdir(output_folder) if f.endswith(".nii.gz") and f.startswith(output_filename)]
    
    if not nifti_files:
        print(f"❌ ERROR: dcm2niix ran but no file starting with '{output_filename}' was created.")
        return None
        
    if len(nifti_files) == 1:
        # Perfect, one file found
        return os.path.join(output_folder, nifti_files[0])
    
    # If multiple files were created (e.g., localizers, different sequences),
    # assume the largest one is the main scan.
    print(f"⚠️ dcm2niix created multiple files: {nifti_files}. Selecting the largest.")
    
    def get_file_size(f):
        return os.path.getsize(os.path.join(output_folder, f))

    largest_file = max(nifti_files, key=get_file_size)
    print(f"✅ Selected largest file: {largest_file}")
    
    return os.path.join(output_folder, largest_file)

def _check_affine_alignment(nifti_path, reference_affine=None):
    """
    Check if a NIfTI file's affine matrix is already aligned (RAS+ orientation).
    This determines whether X-axis flip is needed for Unity coordinate system compatibility.
    
    Unity's OBJ importer applies an X-axis flip to convert from right-handed (OBJ) to 
    left-handed (Unity) coordinate systems. Files that are already in RAS+ orientation
    need this flip to be applied in Python before saving OBJ files.
    
    Args:
        nifti_path: Path to NIfTI file to check
        reference_affine: Reference affine matrix (if None, checks for RAS+ orientation)
    
    Returns:
        tuple: (is_aligned, max_diff, alignment_info)
            - is_aligned: True if file is in RAS+ orientation
            - max_diff: Maximum difference from reference (0.0 if no reference)
            - alignment_info: Dictionary with alignment details
    """
    import nibabel as nib
    import numpy as np
    
    img = nib.load(nifti_path)
    affine = img.affine
    
    # If no reference provided, check if affine is close to RAS+ (identity-like with positive diagonal)
    if reference_affine is None:
        # Check if the affine matrix has positive diagonal elements in the rotation part
        # and small off-diagonal elements (indicating RAS+ orientation)
        rotation_part = affine[:3, :3]
        diagonal = np.diag(rotation_part)
        off_diagonal = rotation_part - np.diag(diagonal)
        
        # RAS+ typically has positive diagonal and small off-diagonal
        is_ras_plus = (np.all(diagonal > 0) and 
                      np.all(np.abs(off_diagonal) < 0.1))
        
        return is_ras_plus, 0.0, {'orientation': 'RAS+' if is_ras_plus else 'non-RAS+'}
    else:
        # Compare with reference
        diff = np.abs(affine - reference_affine)
        max_diff = np.max(diff)
        is_aligned = max_diff < 1e-3
        
        return is_aligned, max_diff, {'max_diff': max_diff, 'mean_diff': np.mean(diff)}


# --------------------------------------------------------------
#  Main actions
# --------------------------------------------------------------
def browse_nifti_file():
    """Browse for a single .nii or .nii.gz file and process it."""
    try:
        # macOS-compatible filetypes format - separate extensions into individual tuples
        path = filedialog.askopenfilename(
            title="Select NIfTI file",
            filetypes=[
                ("NIfTI files", "*.nii.gz"),
                ("NIfTI files", "*.nii"),
                ("All files", "*.*")
            ]
        )
        # Normalize path and check if it's a valid string (not empty tuple or None)
        if not path or not isinstance(path, str) or not path.strip():
            return
        
        # Normalize the path for cross-platform compatibility
        path = os.path.normpath(path)
        
        if not path.lower().endswith((".nii", ".nii.gz")):
            messagebox.showerror("Error", "Please select a .nii or .nii.gz file.")
            return

        name = os.path.splitext(os.path.basename(path))[0].replace(".nii","")
        export = get_export_folder(name)
        os.makedirs(export, exist_ok=True)
        
        clear_export_folder(export)
        
        out_txt = os.path.join(export, "classifier_results.txt")

        run_in_background(nifti_path=path, export_folder=export, classifier_output_path=out_txt)
    except Exception as e:
        import traceback
        traceback.print_exc()
        messagebox.showerror("Error", f"Failed to open file dialog:\n{e}")

def browse_dicom_folder():
    """Browse for a folder of DICOM files, convert it, and process it."""
    try:
        path = filedialog.askdirectory(title="Select Folder Containing DICOM Files")
        # Normalize path and check if it's a valid string (not empty tuple or None)
        if not path or not isinstance(path, str) or not path.strip():
            return
        
        # Normalize the path for cross-platform compatibility
        path = os.path.normpath(path)

        name = os.path.basename(path)
        export = get_export_folder(name)
        os.makedirs(export, exist_ok=True)
        
        clear_export_folder(export)
        
        out_txt = os.path.join(export, "classifier_results.txt")
        
        # Pass the DICOM path. The worker thread will handle conversion.
        run_in_background(dicom_path=path, export_folder=export, classifier_output_path=out_txt)
    except Exception as e:
        import traceback
        traceback.print_exc()
        messagebox.showerror("Error", f"Failed to open folder dialog:\n{e}")

def run_in_background(nifti_path=None, dicom_path=None, export_folder=None, classifier_output_path=None):
    nifti_btn.config(state="disabled")
    dicom_btn.config(state="disabled")
    
    if dicom_path:
        status_var.set("Starting DICOM conversion...")
    elif nifti_path:
        status_var.set("Preparing NIfTI file...")
    else:
        status_var.set("Processing NIfTI... this can take a few minutes.")
    root.update_idletasks()

    def worker():
        try:
            # --- Part 1: Get NIfTI path (convert if needed) ---
            local_nifti_path = nifti_path
            needs_unity_x_flip = False  # Track if Unity X-flip is needed
            
            if dicom_path:
                # DICOM files are converted via dcm2niix, which produces files in the correct
                # coordinate system that Unity expects. No X-axis flip needed.
                root.after(0, status_var.set, "Converting DICOM to NIfTI...")
                local_nifti_path = run_dcm2niix(dicom_path, export_folder)
                if not local_nifti_path:
                    raise Exception("dcm2niix failed to produce a .nii.gz file.")
                needs_unity_x_flip = False  # dcm2niix output is already in correct coordinate system
                root.after(0, status_var.set, "DICOM conversion complete. Starting processing...")
            elif nifti_path:
                # Check alignment to determine if X-axis flip is needed for Unity compatibility
                # Unity's OBJ importer applies an X-axis flip, so we need to compensate:
                # - If file is already aligned (RAS+): apply X-flip in Python before saving OBJ
                # - If file is not aligned: don't apply X-flip (file would need normalization, but we skip it)
                root.after(0, status_var.set, "Checking NIfTI alignment...")
                is_aligned, max_diff, alignment_info = _check_affine_alignment(nifti_path)
                
                # Always use the original file (no normalization to avoid data loss)
                local_nifti_path = nifti_path
                
                if is_aligned:
                    # File is already in RAS+ orientation - Unity's OBJ importer will flip X-axis,
                    # so we pre-flip it in Python to compensate
                    print(f"✅ NIfTI file is already aligned (RAS+), using original file")
                    print(f"   Note: Mesh vertices will be X-flipped for Unity coordinate system compatibility")
                    needs_unity_x_flip = True
                    root.after(0, status_var.set, "NIfTI file ready. Starting processing...")
                else:
                    # File is not aligned - would normally need normalization, but we skip it
                    # Don't apply X-flip since the coordinate system is different
                    print(f"⚠️  NIfTI file is not aligned (non-RAS+), using original file without X-flip")
                    needs_unity_x_flip = False
                    root.after(0, status_var.set, "NIfTI file ready. Starting processing...")
            
            if not local_nifti_path:
                raise Exception("No valid NIfTI or DICOM path was provided.")
                
            # --- Part 2: Run original processing pipeline ---
            from HealthyVsSickClassifier.HealthyVsSickClassifier import main as run_healthy_vs_sick
            from AIClassifier.AIClassifier import run_ai_classifier
            from bodySegmentator import main as segment_to_objs
            import json

            selected_mode = seg_mode.get() ## get selected segmentation mode
            detected_text = "N/A" # Default text if not heart mode

            ## if heart mode, run healthy vs sick + ai classifier
            if(selected_mode == "heart"):
                print("🫀 Heart segmentation mode selected.")
                healthy_res = run_healthy_vs_sick(local_nifti_path)
                final_result = {"healthy_vs_sick": healthy_res}

                if healthy_res.get("is_sick"):
                    print("🧠 Running ASD/VSD classifier...")
                    detailed = run_ai_classifier(local_nifti_path)
                    final_result["asd_vsd_result"] = detailed
                    detected_text = detailed["predicted"]
                else:
                    detected_text = healthy_res["label"]

                json_path = os.path.join(export_folder, "classifier_results.json")
                with open(json_path, "w") as jf:
                    json.dump(final_result, jf, indent=2)

                print(f"🗂 JSON results saved to {json_path}")
                print(f"✅ Final detected: {detected_text}")

            # --- segmentation mode check ---
            print(f"🩻 Running segmentation mode: {selected_mode}")

            # Pass needs_unity_x_flip flag to segment_to_objs
            exported = segment_to_objs(local_nifti_path, export_folder, selected_mode, needs_unity_x_flip=needs_unity_x_flip)
            root.after(0, on_success, exported, export_folder, detected_text)

        except Exception as e:
            root.after(0, on_error, e)
        finally:
            root.after(0, on_done)

    threading.Thread(target=worker, daemon=True).start()

def on_success(_, export_folder, detected):
    text = detected if isinstance(detected, str) else ", ".join(detected)
    messagebox.showinfo(
        "Success",
        f"✅ Export finished.\n\nDetected diseases: {text}\n\nFiles saved to:\n{os.path.abspath(export_folder)}"
    )
    status_var.set(f"Done. Saved to {os.path.abspath(export_folder)}")

def on_error(err):
    import traceback
    traceback.print_exc() # Print full error to console for debugging
    messagebox.showerror("Error", f"❌ Something went wrong:\n\n{err}")
    status_var.set("Error during processing.")

def on_done():
    nifti_btn.config(state="normal")
    dicom_btn.config(state="normal")

def launch_project():
    exe = get_exe_path()
    if not os.path.exists(exe):
        messagebox.showerror("Error", f"Unity exe not found:\n{exe}")
        return
    time.sleep(1.0)
    try:
        subprocess.Popen([exe], cwd=os.path.dirname(exe))
    except Exception as e:
        messagebox.showerror("Error", f"Failed to launch project:\n{e}")


# --------------------------------------------------------------
#  GUI setup
# --------------------------------------------------------------
def main():
    global root, nifti_btn, dicom_btn, status_var, seg_mode

    root = tk.Tk()
    root.title(APP_TITLE)
    root.geometry("400x300") # Made window taller for new button
    
    # macOS-specific: Ensure window is fully initialized before showing dialogs
    # This prevents NSInvalidArgumentException issues
    if sys.platform == 'darwin':
        root.update_idletasks()
        root.lift()
        try:
            root.attributes('-topmost', True)
            root.after_idle(lambda: root.attributes('-topmost', False))
        except:
            pass  # attributes may not be available on all tkinter versions

    tk.Label(root, text="Upload CT Scan").pack(pady=(10, 0))
    tk.Label(root, text="(Select .nii.gz file OR DICOM folder)").pack(pady=(0, 10))

    # --- segmentation mode selector ---
    seg_mode = tk.StringVar(value="heart")  # default option
    frame = tk.LabelFrame(root, text="Segmentation Mode", padx=10, pady=5)
    frame.pack(pady=5, padx=10, fill="x")

    tk.Radiobutton(frame, text="Heart Segmentation", variable=seg_mode, value="heart").pack(anchor="w")
    tk.Radiobutton(frame, text="Total Segmentation", variable=seg_mode, value="total").pack(anchor="w")

    # --- Upload Buttons ---
    nifti_btn = tk.Button(root, text="Browse .nii.gz File", command=browse_nifti_file, width=25)
    nifti_btn.pack(pady=5)
    
    dicom_btn = tk.Button(root, text="Browse DICOM Folder", command=browse_dicom_folder, width=25)
    dicom_btn.pack(pady=5)
    
    tk.Button(root, text="Launch Beat Saver", command=launch_project, width=25).pack(pady=8)

    status_var = tk.StringVar(value="Idle.")
    tk.Label(root, textvariable=status_var, fg="gray").pack(pady=8, side="bottom")

    root.mainloop()


if __name__ == "__main__":
    main()