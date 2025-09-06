# gui_segmenter.py
import os
import threading
import tkinter as tk
from tkinter import filedialog, messagebox

# If your function is named segment_to_objs in segment_to_objs.py:
# from segment_to_objs import segment_to_objs as convert_nifti_to_obj

# If you already have BodySegmentator.convert_nifti_to_obj, use this instead:
from BodySegmentator import convert_nifti_to_obj  # make sure this path/name is correct

APP_TITLE = "CT Uploader App"

def browse_file():
    path = filedialog.askopenfilename(
        title="Select NIfTI file",
        filetypes=[("NIfTI files", "*.nii *.nii.gz")]
    )
    if not path:
        return

    # Compute output dir ../shared_output/<basename>
    base = os.path.basename(path)
    base = base.replace(".nii.gz", "").replace(".nii", "")
    export_folder = os.path.join("..", "shared_output", base)
    os.makedirs(export_folder, exist_ok=True)

    # Kick off background work
    run_in_background(nifti_path=path, export_folder=export_folder)

def run_in_background(nifti_path: str, export_folder: str):
    # Disable UI and show status
    browse_btn.config(state="disabled")
    status_var.set("Processing… this can take a few minutes.")
    root.update_idletasks()

    def worker():
        try:
            exported = convert_nifti_to_obj(nifti_path, export_folder)
            # Post result back to UI thread
            root.after(0, on_success, exported, export_folder)
        except Exception as e:
            root.after(0, on_error, e)
        finally:
            root.after(0, on_done)

    threading.Thread(target=worker, daemon=True).start()

def on_success(exported_paths, export_folder):
    if exported_paths:
        messagebox.showinfo(
            "Success",
            f"Exported {len(exported_paths)} OBJ files to:\n{os.path.abspath(export_folder)}"
        )
        status_var.set(f"Done. Saved to {os.path.abspath(export_folder)}")
    else:
        messagebox.showwarning("No Structures Found", "No anatomical labels found in the scan.")
        status_var.set("No structures found.")

def on_error(err: Exception):
    messagebox.showerror("Error", f"Something went wrong:\n{err}")
    status_var.set("Error during processing.")

def on_done():
    browse_btn.config(state="normal")

# ----------------- GUI -----------------
root = tk.Tk()
root.title(APP_TITLE)
root.geometry("380x170")

title_lbl = tk.Label(root, text="Upload CT Scan (.nii or .nii.gz)")
title_lbl.pack(pady=10)

browse_btn = tk.Button(root, text="Browse and Upload", command=browse_file, width=25)
browse_btn.pack(pady=5)

status_var = tk.StringVar(value="Idle.")
status_lbl = tk.Label(root, textvariable=status_var, fg="gray")
status_lbl.pack(pady=8)

root.mainloop()

