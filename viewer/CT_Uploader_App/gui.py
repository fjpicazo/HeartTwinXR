import os
import threading
import tkinter as tk
from tkinter import filedialog, messagebox
import multiprocessing
import subprocess
import time  # ← added

# Add this at the top to fix Windows multiprocessing issues
if __name__ == "__main__":
    multiprocessing.freeze_support()

# Imports from your project
from bodySegmentator import main as segment_to_objs
from AIClassifier.AIClassifier import run_ai_classifier

APP_TITLE = "CT Uploader App"

# ----------------- Paths -----------------
def get_repo_root() -> str:
    """Repo root = 2 levels above gui.py"""
    here = os.path.dirname(os.path.abspath(__file__))         # .../viewer/CT_Uploader_App
    return os.path.abspath(os.path.join(here, "..", ".."))    # repo root

def get_exe_path() -> str:
    """Unity exe path"""
    return os.path.abspath(os.path.join(get_repo_root(), "CT_Project", "My project.exe"))

def get_api_exe_path() -> str:
    """HeartBuddy API exe path"""
    return os.path.abspath(os.path.join(
        get_repo_root(), "backend", "heartBuddyFlaskAPI", "dist", "HeartBuddyApi.exe"
    ))

def get_export_folder(case_name: str) -> str:
    """Where to write OBJ meshes + classifier output"""
    return os.path.abspath(os.path.join(get_repo_root(), "CT_Project", "Build_CT_Models"))

# ----------------- Actions -----------------
def browse_file():
    path = filedialog.askopenfilename(
        title="Select NIfTI file",
        filetypes=[("NIfTI files", "*.nii *.nii.gz")]
    )
    if not path:
        return

    # Compute output dir ../shared_output/<basename>
    base = os.path.basename(path)
    base_no_ext = base.replace(".nii.gz", "").replace(".nii", "")
    export_folder = get_export_folder(base_no_ext)
    os.makedirs(export_folder, exist_ok=True)
    
    # Create a file path for the classifier output
    classifier_output_path = os.path.join(export_folder, "classifier_results.txt")

    # Kick off background work
    run_in_background(
        nifti_path=path, 
        export_folder=export_folder, 
        classifier_output_path=classifier_output_path
    )

def run_in_background(nifti_path: str, export_folder: str, classifier_output_path: str):
    browse_btn.config(state="disabled")
    status_var.set("Processing… this can take a few minutes.")
    root.update_idletasks()

    def worker():
        try:
            # Run classifier + segmentation
            detected_diseases = run_ai_classifier(nifti_path, classifier_output_path)
            exported = segment_to_objs(nifti_path, export_folder)
            
            # Post result back to UI thread
            root.after(0, on_success, exported, export_folder, detected_diseases)
        except Exception as e:
            root.after(0, on_error, e)
        finally:
            root.after(0, on_done)

    threading.Thread(target=worker, daemon=True).start()

def on_success(_, export_folder, detected_diseases):
    messagebox.showinfo(
        "Success",
        f"Export finished.\nDetected diseases: {', '.join(detected_diseases)}\nFiles are in:\n{os.path.abspath(export_folder)}"
    )
    status_var.set(f"Done. Saved to {os.path.abspath(export_folder)}")

def on_error(err: Exception):
    messagebox.showerror("Error", f"Something went wrong:\n{err}")
    status_var.set("Error during processing.")

def on_done():
    browse_btn.config(state="normal")

def launch_project():
    """Launch API first, then Unity (minimal change)."""
    api_path = get_api_exe_path()
    unity_path = get_exe_path()

    missing = []
    if not os.path.exists(api_path):
        missing.append(f"API exe not found:\n{api_path}")
    if not os.path.exists(unity_path):
        missing.append(f"Unity exe not found:\n{unity_path}")
    if missing:
        messagebox.showerror("Error", "\n\n".join(missing))
        return

    api_ok = True
    try:
        subprocess.Popen([api_path], cwd=os.path.dirname(api_path))
    except Exception as e:
        api_ok = False
        messagebox.showerror("Error", f"Failed to launch HeartBuddy API:\n{e}")

    # small delay so API can bind its port
    time.sleep(1.5)

    try:
        subprocess.Popen([unity_path], cwd=os.path.dirname(unity_path))  # Unity likes its working dir
        if api_ok:
            messagebox.showinfo("Launching", "Started HeartBuddy API and Unity project.")
        else:
            messagebox.showwarning("Launching (API issue)", "Unity started, but the API failed to launch.")
    except Exception as e:
        messagebox.showerror("Error", f"Failed to launch project:\n{e}")

# ----------------- GUI -----------------
def main():
    global root, browse_btn, status_var

    root = tk.Tk()
    root.title(APP_TITLE)
    root.geometry("380x200")

    title_lbl = tk.Label(root, text="Upload CT Scan (.nii or .nii.gz)")
    title_lbl.pack(pady=10)

    browse_btn = tk.Button(root, text="Browse and Upload", command=browse_file, width=25)
    browse_btn.pack(pady=5)

    launch_btn = tk.Button(root, text="Launch Heart Buddy", command=launch_project, width=25)
    launch_btn.pack(pady=8)

    status_var = tk.StringVar(value="Idle.")
    status_lbl = tk.Label(root, textvariable=status_var, fg="gray")
    status_lbl.pack(pady=8)

    root.mainloop()

if __name__ == "__main__":
    main()
