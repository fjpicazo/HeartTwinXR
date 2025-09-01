from pathlib import Path
import json
from datetime import datetime, timedelta

def clean_completed_jobs():
    """Remove files from completed jobs to keep folder tidy"""
    print("🧹 Cleaning up completed jobs...")
    
    status_dir = Path("status")
    uploads_dir = Path("uploads") 
    results_dir = Path("results")
    
    if not status_dir.exists():
        print("No status folder found")
        return
    
    removed_count = 0
    
    # Find completed jobs
    for status_file in status_dir.glob("*.json"):
        try:
            with open(status_file, 'r') as f:
                status_data = json.load(f)
            
            # Only clean up completed jobs (keep failed ones for debugging)
            if status_data.get('status') == 'completed':
                job_id = status_data['job_id']
                
                # Remove the files for this job
                files_removed = []
                
                # Remove upload file
                for upload_file in uploads_dir.glob(f"{job_id}_*"):
                    upload_file.unlink()
                    files_removed.append(upload_file.name)
                
                # Remove result file  
                for result_file in results_dir.glob(f"{job_id}_*"):
                    result_file.unlink()
                    files_removed.append(result_file.name)
                
                # Remove status file
                status_file.unlink()
                files_removed.append(status_file.name)
                
                if files_removed:
                    print(f"  ✅ Removed job {job_id[:8]}... ({len(files_removed)} files)")
                    removed_count += 1
                    
        except Exception as e:
            print(f"  ❌ Error processing {status_file.name}: {e}")
    
    print(f" Cleaned up {removed_count} completed jobs")

def show_current_files():
    """Show what's currently in your api folder"""
    print(" Current API folder contents:")
    print("=" * 40)
    
    folders = ["uploads", "results", "status"]
    total_files = 0
    
    for folder in folders:
        folder_path = Path(folder)
        if folder_path.exists():
            files = list(folder_path.glob("*"))
            print(f"  {folder}/: {len(files)} files")
            total_files += len(files)
        else:
            print(f"  {folder}/: (doesn't exist yet)")
    
    print(f"\nTotal files to manage: {total_files}")
    
    if total_files > 10:
        print(" Tip: Run cleanup to remove completed jobs")

def quick_reset():
    """Remove all generated files (for testing)"""
    print(" This will delete all uploads, results, and status files")
    confirm = input("Type 'yes' to confirm: ").lower()
    
    if confirm == 'yes':
        removed = 0
        folders = ["uploads", "results", "status"]
        
        for folder in folders:
            folder_path = Path(folder)
            if folder_path.exists():
                for file_path in folder_path.glob("*"):
                    if file_path.is_file():
                        file_path.unlink()
                        removed += 1
        
        print(f" Removed {removed} files")
    else:
        print("❌ Reset cancelled")

if __name__ == "__main__":
    print("🔧 API Cleanup Tool")
    print("1. Show current files")
    print("2. Clean completed jobs")  
    print("3. Reset all files")
    
    choice = input("\nChoose (1-3): ").strip()
    
    if choice == "1":
        show_current_files()
    elif choice == "2":
        clean_completed_jobs()
    elif choice == "3":
        quick_reset()
    else:
        print("Invalid choice")