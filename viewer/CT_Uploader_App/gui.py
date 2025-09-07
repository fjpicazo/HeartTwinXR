import os
import threading
import tkinter as tk
from tkinter import filedialog, messagebox
import multiprocessing

# Add this at the top to fix Windows multiprocessing issues
if __name__ == "__main__":
    multiprocessing.freeze_support()

# If your function is named segment_to_objs in segment_to_objs.py:
# from segment_to_objs import segment_to_objs as convert_nifti_to_obj

# If you already have bodySegmentator.segment_to_objs, use this instead:
from bodySegmentator import main as segment_to_objs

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
            exported = segment_to_objs(nifti_path, export_folder)
            # Post result back to UI thread
            root.after(0, on_success, exported, export_folder)
        except Exception as e:
            root.after(0, on_error, e)
        finally:
            root.after(0, on_done)

    threading.Thread(target=worker, daemon=True).start()

def on_success(_, export_folder):
    messagebox.showinfo(
        "Success",
        f"Export finished.\nFiles are in:\n{os.path.abspath(export_folder)}"
    )
    status_var.set(f"Done. Saved to {os.path.abspath(export_folder)}")

def on_error(err: Exception):
    messagebox.showerror("Error", f"Something went wrong:\n{err}")
    status_var.set("Error during processing.")

def on_done():
    browse_btn.config(state="normal")

def main():
    global root, browse_btn, status_var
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

if __name__ == "__main__":
    multiprocessing.freeze_support()
    main()