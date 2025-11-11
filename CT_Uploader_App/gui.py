import os, threading, tkinter as tk
from tkinter import filedialog, messagebox
import multiprocessing, subprocess, time, shutil

if __name__ == "__main__":
    multiprocessing.freeze_support()

APP_TITLE = "CT Uploader App"

# --------------------------------------------------------------
#  Path helpers
# --------------------------------------------------------------
def get_repo_root():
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
                # Clear subdirectories as well
                shutil.rmtree(item_path)
                cleared_count += 1
        except Exception as e:
            print(f"⚠️ Could not delete {item}: {e}")
    
    if cleared_count > 0:
        print(f"✅ Cleared {cleared_count} item(s) from export folder")


# --------------------------------------------------------------
#  Main actions
# --------------------------------------------------------------
def browse_file():
    path = filedialog.askopenfilename(title="Select NIfTI file")
    if not path:
        return
    if not path.lower().endswith((".nii", ".nii.gz")):
        messagebox.showerror("Error", "Please select a .nii or .nii.gz file.")
        return

    name = os.path.splitext(os.path.basename(path))[0].replace(".nii","")
    export = get_export_folder(name)
    os.makedirs(export, exist_ok=True)
    
    # Clear all existing files in the export folder before processing
    clear_export_folder(export)
    
    out_txt = os.path.join(export, "classifier_results.txt")

    run_in_background(path, export, out_txt)

def run_in_background(nifti_path, export_folder, classifier_output_path):
    browse_btn.config(state="disabled")
    status_var.set("Processing… this can take a few minutes.")
    root.update_idletasks()

    def worker():
        try:
            from HealthyVsSickClassifier.HealthyVsSickClassifier import main as run_healthy_vs_sick
            from AIClassifier.AIClassifier import run_ai_classifier
            from bodySegmentator import main as segment_to_objs
            import json

            selected_mode = seg_mode.get() ## get selected segmentation mode

            ## if heart mode, run healthy vs sick + ai classifier
            if(selected_mode == "heart"):
                print("🫀 Heart segmentation mode selected.")
                healthy_res = run_healthy_vs_sick(nifti_path)
                final_result = {"healthy_vs_sick": healthy_res}

                if healthy_res.get("is_sick"):
                    print("🧠 Running ASD/VSD classifier...")
                    detailed = run_ai_classifier(nifti_path)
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

            exported = segment_to_objs(nifti_path, export_folder,selected_mode)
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
    messagebox.showerror("Error", f"❌ Something went wrong:\n\n{err}")
    status_var.set("Error during processing.")

def on_done():
    browse_btn.config(state="normal")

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
    global root, browse_btn, status_var, seg_mode

    root = tk.Tk()
    root.title(APP_TITLE)
    root.geometry("400x260")

    tk.Label(root, text="Upload CT Scan (.nii or .nii.gz)").pack(pady=10)

    # --- segmentation mode selector ---
    seg_mode = tk.StringVar(value="heart")  # default option
    frame = tk.LabelFrame(root, text="Segmentation Mode", padx=10, pady=5)
    frame.pack(pady=5)

    tk.Radiobutton(frame, text="Heart Segmentation", variable=seg_mode, value="heart").pack(anchor="w")
    tk.Radiobutton(frame, text="Total Segmentation", variable=seg_mode, value="total").pack(anchor="w")

    browse_btn = tk.Button(root, text="Browse and Upload", command=browse_file, width=25)
    browse_btn.pack(pady=6)
    tk.Button(root, text="Launch Heart Buddy", command=launch_project, width=25).pack(pady=8)

    status_var = tk.StringVar(value="Idle.")
    tk.Label(root, textvariable=status_var, fg="gray").pack(pady=8)

    root.mainloop()


if __name__ == "__main__":
    main()
