import tkinter as tk
from tkinter import filedialog, messagebox
import os
from heart_segmenter_module import convert_nifti_to_obj  # Make sure this matches your actual filename

def browse_file():
    file_path = filedialog.askopenfilename(filetypes=[("NIfTI files", "*.nii *.nii.gz")])
    if file_path:
        # Get base filename without extension
        base_name = os.path.basename(file_path)
        base_name = base_name.replace('.nii.gz', '').replace('.nii', '')

        # Create a folder for this patient in shared_output
        export_folder = os.path.join("..", "shared_output", base_name)
        os.makedirs(export_folder, exist_ok=True)

        try:
            exported = convert_nifti_to_obj(file_path, export_folder)
            if exported:
                messagebox.showinfo("Success", f"Exported {len(exported)} OBJ files to:\n{export_folder}")
            else:
                messagebox.showwarning("No Structures Found", "No anatomical labels found in the scan.")
        except Exception as e:
            messagebox.showerror("Error", f"Something went wrong:\n{e}")

# GUI Setup
root = tk.Tk()
root.title("CT Uploader App")
root.geometry("350x160")

label = tk.Label(root, text="Upload CT Scan (.nii or .nii.gz)")
label.pack(pady=12)

button = tk.Button(root, text="Browse and Upload", command=browse_file, width=25)
button.pack(pady=5)

root.mainloop()
