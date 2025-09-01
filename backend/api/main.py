from fastapi import FastAPI, UploadFile, File, HTTPException, BackgroundTasks
from fastapi.responses import JSONResponse, FileResponse
from fastapi.middleware.cors import CORSMiddleware
import uuid
import os
import shutil
from pathlib import Path
import json
from datetime import datetime
from typing import Dict, Optional
import asyncio

app = FastAPI(title="Medical Imaging Pipeline API", version="1.0.0")

# Add CORS for Unity integration
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],  # Configure this properly for production
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

# Configuration
UPLOAD_DIR = Path("uploads")
RESULTS_DIR = Path("results")
STATUS_DIR = Path("status")
MAX_FILE_SIZE = 100 * 1024 * 1024  # 100MB limit

# Create directories
for dir_path in [UPLOAD_DIR, RESULTS_DIR, STATUS_DIR]:
    dir_path.mkdir(exist_ok=True)

# In-memory job status (use database for production)
job_status: Dict[str, dict] = {}

def update_job_status(job_id: str, status: str, message: str = "", progress: int = 0, result_path: str = ""):
    """Update job status and save to file"""
    job_info = {
        "job_id": job_id,
        "status": status,
        "message": message,
        "progress": progress,
        "result_path": result_path,
        "updated_at": datetime.now().isoformat()
    }
    
    job_status[job_id] = job_info
    
    # Save to file for persistence
    status_file = STATUS_DIR / f"{job_id}.json"
    with open(status_file, 'w') as f:
        json.dump(job_info, f)

async def process_pipeline(job_id: str, file_path: Path):
    """Main processing pipeline"""
    try:
        update_job_status(job_id, "processing", "Starting pipeline...", 10)
        
        # Simulate processing steps with delays
        await asyncio.sleep(2)  # File validation
        update_job_status(job_id, "processing", "Validating NII file...", 20)
        
        await asyncio.sleep(3)  # TotalSegmentator
        update_job_status(job_id, "processing", "Running TotalSegmentator...", 50)
        
        await asyncio.sleep(5)  # Mesh generation
        update_job_status(job_id, "processing", "Generating mesh...", 80)
        
        # Create mock result file (replace with actual mesh generation)
        result_file = RESULTS_DIR / f"{job_id}_mesh.obj"
        create_mock_obj_file(result_file)
        
        await asyncio.sleep(1)
        update_job_status(job_id, "completed", "Pipeline completed successfully!", 100, str(result_file))
        
    except Exception as e:
        update_job_status(job_id, "failed", f"Error: {str(e)}", 0)

def create_mock_obj_file(file_path: Path):
    """Create a simple mock OBJ file for testing"""
    obj_content = """# Simple cube OBJ file
v 0.0 0.0 0.0
v 1.0 0.0 0.0
v 1.0 1.0 0.0
v 0.0 1.0 0.0
v 0.0 0.0 1.0
v 1.0 0.0 1.0
v 1.0 1.0 1.0
v 0.0 1.0 1.0

f 1 2 3 4
f 5 8 7 6
f 1 5 6 2
f 2 6 7 3
f 3 7 8 4
f 5 1 4 8
"""
    with open(file_path, 'w') as f:
        f.write(obj_content)

@app.get("/")
async def root():
    return {"message": "Medical Imaging Pipeline API", "status": "running"}

@app.post("/upload-scan")
async def upload_scan(background_tasks: BackgroundTasks, file: UploadFile = File(...)):
    """Upload CT scan file and start processing"""
    
    # Validate file type
    if not file.filename.endswith('.nii.gz'):
        raise HTTPException(status_code=400, detail="Only .nii.gz files are supported")
    
    # Check file size
    file_size = 0
    temp_file_path = None
    
    try:
        # Generate job ID
        job_id = str(uuid.uuid4())
        
        # Save uploaded file
        file_path = UPLOAD_DIR / f"{job_id}_{file.filename}"
        
        with open(file_path, "wb") as buffer:
            content = await file.read()
            file_size = len(content)
            
            if file_size > MAX_FILE_SIZE:
                raise HTTPException(
                    status_code=413, 
                    detail=f"File too large. Maximum size is {MAX_FILE_SIZE / (1024*1024):.0f}MB"
                )
            
            buffer.write(content)
        
        # Initialize job status
        update_job_status(job_id, "queued", "File uploaded, processing queued", 0)
        
        # Start background processing
        background_tasks.add_task(process_pipeline, job_id, file_path)
        
        return {
            "job_id": job_id,
            "filename": file.filename,
            "file_size": file_size,
            "status": "queued",
            "message": "File uploaded successfully, processing started"
        }
    
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Upload failed: {str(e)}")

@app.get("/status/{job_id}")
async def get_job_status(job_id: str):
    """Get processing status for a job"""
    
    # Try memory first
    if job_id in job_status:
        return job_status[job_id]
    
    # Try loading from file
    status_file = STATUS_DIR / f"{job_id}.json"
    if status_file.exists():
        with open(status_file, 'r') as f:
            status_data = json.load(f)
            job_status[job_id] = status_data  # Cache in memory
            return status_data
    
    raise HTTPException(status_code=404, detail="Job not found")

@app.get("/download/{job_id}")
async def download_result(job_id: str):
    """Download the generated mesh file"""
    
    # Get job status
    try:
        status_data = await get_job_status(job_id)
    except HTTPException:
        raise HTTPException(status_code=404, detail="Job not found")
    
    if status_data["status"] != "completed":
        raise HTTPException(status_code=400, detail="Job not completed yet")
    
    result_path = Path(status_data["result_path"])
    if not result_path.exists():
        raise HTTPException(status_code=404, detail="Result file not found")
    
    return FileResponse(
        path=result_path,
        filename=f"{job_id}_mesh.obj",
        media_type="application/octet-stream"
    )

@app.get("/jobs")
async def list_jobs():
    """List all jobs and their status"""
    jobs = []
    
    # Load all status files
    for status_file in STATUS_DIR.glob("*.json"):
        with open(status_file, 'r') as f:
            job_data = json.load(f)
            jobs.append({
                "job_id": job_data["job_id"],
                "status": job_data["status"],
                "progress": job_data["progress"],
                "updated_at": job_data["updated_at"]
            })
    
    return {"jobs": sorted(jobs, key=lambda x: x["updated_at"], reverse=True)}

@app.delete("/jobs/{job_id}")
async def delete_job(job_id: str):
    """Delete a job and its files"""
    
    try:
        # Remove from memory
        if job_id in job_status:
            del job_status[job_id]
        
        # Remove status file
        status_file = STATUS_DIR / f"{job_id}.json"
        if status_file.exists():
            status_file.unlink()
        
        # Remove uploaded file
        for upload_file in UPLOAD_DIR.glob(f"{job_id}_*"):
            upload_file.unlink()
        
        # Remove result file
        for result_file in RESULTS_DIR.glob(f"{job_id}_*"):
            result_file.unlink()
        
        return {"message": f"Job {job_id} deleted successfully"}
    
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to delete job: {str(e)}")

if __name__ == "__main__":
    import uvicorn
    uvicorn.run(app, host="0.0.0.0", port=8000)