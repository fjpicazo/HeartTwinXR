import tkinter as tk
from tkinter import filedialog, messagebox
import os
import subprocess
import glob

# ---------------------------------------
# Path helpers (based on your repo layout)
# gui.py : .../viewer/CT_Uploader_App/gui.py
# exe   : .../CT_Project/My project.exe
# out   : .../scanToObjOutput/<case>
# ---------------------------------------

def get_repo_root() -> str:
    here = os.path.dirname(os.path.abspath(__file__))         # .../viewer/CT_Uploader_App
    return os.path.abspath(os.path.join(here, "..", ".."))    # repo root

def get_exe_path() -> str:
    return os.path.abspath(os.path.join(get_repo_root(), "CT_Project", "My project.exe"))

def get_export_folder(case_name: str) -> str:
    # Where we want the OBJ meshes written
    return os.path.abspath(os.path.join(get_repo_root(), "scanToObjOutput", case_name))


# ---------------------------------------
# Segmentator bridge (uses bodySegmentator.main)
# ---------------------------------------
def run_segmentator(nifti_path: str, export_folder: str):
    """
    Calls bodySegmentator.main(nifti_path, export_folder) from the repo root so
    its internal relative paths (e.g., scanToObjOutput/segmentationMask) resolve.
    Returns a list of OBJ files created in export_folder.
    """
    try:
        import bodySegmentator as bs  # bodySegmentator.py is next to gui.py per your screenshot
    except Exception as e:
        raise RuntimeError(f"Could not import bodySegmentator.py: {e}")

    # Ensure we run from the repo root so relative paths inside bodySegmentator work
    repo_root = get_repo_root()
    prev_cwd = os.getcwd()
    os.makedirs(export_folder, exist_ok=True)

    try:
        os.chdir(repo_root)
        bs.main(nifti_path, export_folder)   # your function signature
    finally:
        os.chdir(prev_cwd)

    # Collect any .obj files that landed in the export folder
    objs = sorted(glob.glob(os.path.join(export_folder, "*.obj")))
    return objs


# ---------------------------------------
# Actions
# ---------------------------------------
def browse_file():
    file_path = filedialog.askopenfilename(filetypes=[("NIfTI files", "*.nii *.nii.gz")])
    if not file_path:
        return

    base_name = os.path.basename(file_path).replace(".nii.gz", "").replace(".nii", "")
    export_folder = get_export_folder(base_name)
    os.makedirs(export_folder, exist_ok=True)

    try:
        exported_objs = run_segmentator(file_path, export_folder)
        count = len(exported_objs)
        if count > 0:
            messagebox.showinfo("Success", f"Exported {count} OBJ files to:\n{export_folder}")
        else:
            messagebox.showwarning("No Structures Found", "No OBJ files were produced.")
    except Exception as e:
        messagebox.showerror("Error", f"Something went wrong:\n{e}")

def launch_project():
    try:
        exe_path = get_exe_path()
        if not os.path.exists(exe_path):
            messagebox.showerror("Error", f"Executable not found:\n{exe_path}")
            return
        subprocess.Popen([exe_path], cwd=os.path.dirname(exe_path))  # Unity needs its working dir
        messagebox.showinfo("Launching", f"Started:\n{exe_path}")
    except Exception as e:
        messagebox.showerror("Error", f"Failed to launch project:\n{e}")


# ---------------------------------------
# GUI
# ---------------------------------------
root = tk.Tk()
root.title("CT Uploader App")
root.geometry("380x220")

label = tk.Label(root, text="Upload CT Scan (.nii or .nii.gz)")
label.pack(pady=12)

button = tk.Button(root, text="Browse and Upload", command=browse_file, width=28)
button.pack(pady=6)

launch_button = tk.Button(root, text="Launch Heart Buddy", command=launch_project, width=28)
launch_button.pack(pady=10)

root.mainloop()
