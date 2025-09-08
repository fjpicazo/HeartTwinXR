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
import logging

# Import the enhanced pipeline
from pipeline import MedicalImagingPipeline

app = FastAPI(title="Medical Imaging Pipeline API", version="1.0.0")

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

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

# Initialize pipeline
pipeline = MedicalImagingPipeline()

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

async def process_pipeline_real(job_id: str, file_path: Path, organ: str = "heart"):
    """Real processing pipeline using the enhanced MedicalImagingPipeline"""
    try:
        logger.info(f"Starting processing for job {job_id}")
        update_job_status(job_id, "processing", "Starting pipeline...", 10)
        
        # Step 1: Validate file
        update_job_status(job_id, "processing", "Validating NII file...", 20)
        if not pipeline.validate_nii_file(file_path):
            update_job_status(job_id, "failed", "Invalid NII file", 0)
            return
        
        # Step 2: Set up result path
        result_file = RESULTS_DIR / f"{job_id}_{organ}_mesh.obj"
        
        # Step 3: Run the complete pipeline
        update_job_status(job_id, "processing", "Running TotalSegmentator and generating mesh...", 50)
        
        # Run pipeline (this includes TotalSegmentator + mesh generation + Taubin smoothing)
        success, message = pipeline.process_full_pipeline(
            input_file=file_path,
            output_file=result_file,
            organ=organ,
            apply_smoothing=True,
            smoothing_iterations=10
        )
        
        if success:
            update_job_status(job_id, "processing", "Finalizing mesh...", 90)
            
            # Verify output file exists
            if result_file.exists():
                file_size = result_file.stat().st_size
                logger.info(f"Generated mesh file: {result_file} ({file_size} bytes)")
                update_job_status(job_id, "completed", f"Pipeline completed successfully! Generated {organ} mesh.", 100, str(result_file))
            else:
                update_job_status(job_id, "failed", "Mesh file was not generated", 0)
        else:
            update_job_status(job_id, "failed", f"Pipeline failed: {message}", 0)
            
    except Exception as e:
        logger.error(f"Pipeline processing failed for job {job_id}: {e}")
        update_job_status(job_id, "failed", f"Error: {str(e)}", 0)

async def process_multiple_organs_real(job_id: str, file_path: Path, organs: list = None):
    """Process multiple organs from a single scan"""
    try:
        logger.info(f"Starting multi-organ processing for job {job_id}")
        update_job_status(job_id, "processing", "Starting multi-organ pipeline...", 10)
        
        # Use default organs if none specified
        if organs is None:
            organs = ["heart", "liver", "lung_upper_lobe_left", "lung_upper_lobe_right"]
        
        # Step 1: Validate file
        update_job_status(job_id, "processing", "Validating NII file...", 15)
        if not pipeline.validate_nii_file(file_path):
            update_job_status(job_id, "failed", "Invalid NII file", 0)
            return
        
        # Step 2: Set up result directory
        result_dir = RESULTS_DIR / job_id
        result_dir.mkdir(exist_ok=True)
        
        # Step 3: Run the multi-organ pipeline
        update_job_status(job_id, "processing", f"Processing {len(organs)} organs...", 30)
        
        success, message = pipeline.process_multiple_organs(
            input_file=file_path,
            output_dir=result_dir,
            organs=organs,
            apply_smoothing=True
        )
        
        if success:
            # List generated files
            generated_files = list(result_dir.glob("*.obj"))
            update_job_status(
                job_id, 
                "completed", 
                f"Multi-organ processing completed! Generated {len(generated_files)} meshes: {', '.join([f.stem for f in generated_files])}", 
                100, 
                str(result_dir)
            )
        else:
            update_job_status(job_id, "failed", f"Multi-organ processing failed: {message}", 0)
            
    except Exception as e:
        logger.error(f"Multi-organ processing failed for job {job_id}: {e}")
        update_job_status(job_id, "failed", f"Error: {str(e)}", 0)

def create_mock_obj_file(file_path: Path):
    """Create a simple mock OBJ file for testing (fallback only)"""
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
    return {
        "message": "Medical Imaging Pipeline API with TotalSegmentator and Taubin Smoothing", 
        "status": "running",
        "version": "2.0.0",
        "features": ["TotalSegmentator", "Taubin Smoothing", "Multi-organ processing"]
    }

@app.post("/upload-scan")
async def upload_scan(
    background_tasks: BackgroundTasks, 
    file: UploadFile = File(...),
    organ: str = "heart",
    multi_organ: bool = False
):
    """Upload CT scan file and start processing"""
    
    # Validate file type
    if not file.filename.endswith('.nii.gz') and not file.filename.endswith('.nii'):
        raise HTTPException(status_code=400, detail="Only .nii.gz and .nii files are supported")
    
    # Check file size
    file_size = 0
    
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
        processing_type = "multi-organ" if multi_organ else f"single organ ({organ})"
        update_job_status(job_id, "queued", f"File uploaded, {processing_type} processing queued", 0)
        
        # Start appropriate background processing
        if multi_organ:
            background_tasks.add_task(process_multiple_organs_real, job_id, file_path)
        else:
            background_tasks.add_task(process_pipeline_real, job_id, file_path, organ)
        
        return {
            "job_id": job_id,
            "filename": file.filename,
            "file_size": file_size,
            "organ": organ,
            "multi_organ": multi_organ,
            "status": "queued",
            "message": f"File uploaded successfully, {processing_type} processing started"
        }
    
    except HTTPException:
        raise
    except Exception as e:
        logger.error(f"Upload failed: {e}")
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
async def download_result(job_id: str, organ: str = None):
    """Download the generated mesh file(s)"""
    
    # Get job status
    try:
        status_data = await get_job_status(job_id)
    except HTTPException:
        raise HTTPException(status_code=404, detail="Job not found")
    
    if status_data["status"] != "completed":
        raise HTTPException(status_code=400, detail="Job not completed yet")
    
    result_path = Path(status_data["result_path"])
    
    if result_path.is_dir():
        # Multi-organ result - zip the directory
        import zipfile
        import tempfile
        
        zip_path = Path(tempfile.gettempdir()) / f"{job_id}_meshes.zip"
        
        with zipfile.ZipFile(zip_path, 'w') as zip_file:
            for obj_file in result_path.glob("*.obj"):
                zip_file.write(obj_file, obj_file.name)
        
        return FileResponse(
            path=zip_path,
            filename=f"{job_id}_meshes.zip",
            media_type="application/zip"
        )
    
    elif result_path.is_file():
        # Single organ result
        return FileResponse(
            path=result_path,
            filename=f"{job_id}_mesh.obj",
            media_type="application/octet-stream"
        )
    else:
        raise HTTPException(status_code=404, detail="Result file not found")

@app.get("/jobs")
async def list_jobs():
    """List all jobs and their status"""
    jobs = []
    
    # Load all status files
    for status_file in STATUS_DIR.glob("*.json"):
        try:
            with open(status_file, 'r') as f:
                job_data = json.load(f)
                jobs.append({
                    "job_id": job_data["job_id"],
                    "status": job_data["status"],
                    "message": job_data["message"],
                    "progress": job_data["progress"],
                    "updated_at": job_data["updated_at"]
                })
        except Exception as e:
            logger.warning(f"Could not load job status from {status_file}: {e}")
    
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
        
        # Remove result files/directories
        for result_item in RESULTS_DIR.glob(f"{job_id}*"):
            if result_item.is_file():
                result_item.unlink()
            elif result_item.is_dir():
                shutil.rmtree(result_item)
        
        return {"message": f"Job {job_id} deleted successfully"}
    
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to delete job: {str(e)}")

@app.get("/health")
async def health_check():
    """Health check endpoint with pipeline status"""
    try:
        # Check if TotalSegmentator is available
        totalseg_available = pipeline.check_totalsegmentator_installation()
        
        return {
            "status": "healthy",
            "totalsegmentator_available": totalseg_available,
            "pipeline_ready": True,
            "timestamp": datetime.now().isoformat()
        }
    except Exception as e:
        return {
            "status": "degraded",
            "error": str(e),
            "timestamp": datetime.now().isoformat()
        }

if __name__ == "__main__":
    import uvicorn
    
    logger.info("Starting Medical Imaging Pipeline API...")
    logger.info("Checking pipeline dependencies...")
    
    # Check pipeline on startup
    try:
        test_pipeline = MedicalImagingPipeline()
        totalseg_available = test_pipeline.check_totalsegmentator_installation()
        logger.info(f"TotalSegmentator available: {totalseg_available}")
        logger.info("Pipeline initialized successfully")
    except Exception as e:
        logger.error(f"Pipeline initialization failed: {e}")
        logger.info("API will start but may have limited functionality")
    
    uvicorn.run(app, host="0.0.0.0", port=8000)