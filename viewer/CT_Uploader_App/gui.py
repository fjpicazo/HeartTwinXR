import os
import threading
import tkinter as tk
from tkinter import filedialog, messagebox
import multiprocessing

# Add this at the top to fix Windows multiprocessing issues
if __name__ == "__main__":
    multiprocessing.freeze_support()

# The functions you need to import from your other files
from bodySegmentator import main as segment_to_objs
from AIClassifier.AIClassifier import run_ai_classifier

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
    base_no_ext = base.replace(".nii.gz", "").replace(".nii", "")
    export_folder = os.path.join("..", "shared_output", base_no_ext)
    os.makedirs(export_folder, exist_ok=True)
    
    # CRITICAL FIX: Create a file path for the classifier output
    classifier_output_path = os.path.join(export_folder, "classifier_results.txt")

    # Kick off background work
    run_in_background(
        nifti_path=path, 
        export_folder=export_folder, 
        classifier_output_path=classifier_output_path
    )

def run_in_background(nifti_path: str, export_folder: str, classifier_output_path: str):
    # Disable UI and show status
    browse_btn.config(state="disabled")
    status_var.set("Processing… this can take a few minutes.")
    root.update_idletasks()

    def worker():
        try:
            # CRITICAL FIX: Pass the complete file path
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
    # This function is now updated to show the detected diseases as well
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
    main()
