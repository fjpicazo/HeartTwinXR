import nibabel as nib
import numpy as np
from pathlib import Path
import subprocess
import tempfile
import logging
from typing import Optional, Tuple
import trimesh

logger = logging.getLogger(__name__)

class MedicalImagingPipeline:
    """Pipeline for processing medical imaging files"""
    
    def __init__(self, temp_dir: Optional[Path] = None):
        self.temp_dir = temp_dir or Path(tempfile.gettempdir())
        
    def validate_nii_file(self, file_path: Path) -> bool:
        """Validate that the NII file is readable"""
        try:
            img = nib.load(str(file_path))
            data = img.get_fdata()
            
            if data.size == 0:
                logger.error("NII file contains no data")
                return False
                
            logger.info(f"NII file validated: shape {data.shape}, dtype {data.dtype}")
            return True
            
        except Exception as e:
            logger.error(f"Failed to validate NII file: {e}")
            return False
    
    def run_totalsegmentator(self, input_path: Path, output_dir: Path) -> bool:
        """Run TotalSegmentator on the input file"""
        try:
            # Create output directory
            output_dir.mkdir(parents=True, exist_ok=True)
            
            # Command to run TotalSegmentator
            # Note: This requires TotalSegmentator to be installed
            cmd = [
                "TotalSegmentator",
                "-i", str(input_path),
                "-o", str(output_dir),
                "--ml"  # Use machine learning model
            ]
            
            logger.info(f"Running TotalSegmentator: {' '.join(cmd)}")
            
            # For now, simulate the process (remove this when ready to use real TotalSegmentator)
            logger.warning("SIMULATION MODE: TotalSegmentator not actually running")
            self._create_mock_segmentation(output_dir)
            return True
            
            # Uncomment this for actual TotalSegmentator usage:
            # result = subprocess.run(cmd, capture_output=True, text=True, timeout=3600)
            # if result.returncode != 0:
            #     logger.error(f"TotalSegmentator failed: {result.stderr}")
            #     return False
            # logger.info("TotalSegmentator completed successfully")
            # return True
            
        except Exception as e:
            logger.error(f"Failed to run TotalSegmentator: {e}")
            return False
    
    def _create_mock_segmentation(self, output_dir: Path):
        """Create mock segmentation files for testing"""
        # Create a few mock organ segmentation files
        organs = ["heart", "liver", "lungs", "kidneys"]
        
        for organ in organs:
            # Create mock NII file for each organ
            mock_data = np.random.randint(0, 2, (64, 64, 32), dtype=np.uint8) * 255
            mock_img = nib.Nifti1Image(mock_data, np.eye(4))
            nib.save(mock_img, output_dir / f"{organ}.nii.gz")
    
    def generate_mesh_from_segmentation(self, segmentation_dir: Path, output_path: Path, 
                                      organ: str = "heart") -> bool:
        """Generate OBJ mesh from segmentation"""
        try:
            # Look for the organ segmentation file
            seg_file = segmentation_dir / f"{organ}.nii.gz"
            
            if not seg_file.exists():
                logger.error(f"Segmentation file not found: {seg_file}")
                return False
            
            # Load segmentation
            img = nib.load(str(seg_file))
            data = img.get_fdata()
            
            # Create mesh using marching cubes
            mesh = self._create_mesh_from_volume(data)
            
            if mesh is None:
                logger.error("Failed to create mesh from volume")
                return False
            
            # Export as OBJ
            mesh.export(str(output_path))
            logger.info(f"Mesh exported to: {output_path}")
            return True
            
        except Exception as e:
            logger.error(f"Failed to generate mesh: {e}")
            return False
    
    def _create_mesh_from_volume(self, volume_data: np.ndarray) -> Optional[trimesh.Trimesh]:
        """Create a mesh from 3D volume data using marching cubes"""
        try:
            from skimage import measure
            
            # Threshold the volume (adjust as needed)
            threshold = volume_data.max() * 0.5
            
            # Use marching cubes to create mesh
            verts, faces, normals, values = measure.marching_cubes(
                volume_data, 
                level=threshold,
                spacing=(1.0, 1.0, 1.0)
            )
            
            # Create trimesh object
            mesh = trimesh.Trimesh(vertices=verts, faces=faces, vertex_normals=normals)
            
            # Smooth the mesh
            mesh = mesh.smoothed()
            
            # Simplify if too many faces (for VR performance)
            if len(mesh.faces) > 50000:
                simplified = mesh.simplify_quadric_decimation(face_count=20000)
                if simplified is not None:
                    mesh = simplified
            
            logger.info(f"Mesh created: {len(mesh.vertices)} vertices, {len(mesh.faces)} faces")
            return mesh
            
        except Exception as e:
            logger.error(f"Failed to create mesh from volume: {e}")
            return None
    
    def process_full_pipeline(self, input_file: Path, output_file: Path, 
                            organ: str = "heart") -> Tuple[bool, str]:
        """Run the complete pipeline"""
        try:
            # Step 1: Validate input
            if not self.validate_nii_file(input_file):
                return False, "Invalid NII file"
            
            # Step 2: Create temporary directory for segmentation
            with tempfile.TemporaryDirectory() as temp_dir:
                temp_path = Path(temp_dir)
                segmentation_dir = temp_path / "segmentation"
                
                # Step 3: Run TotalSegmentator
                if not self.run_totalsegmentator(input_file, segmentation_dir):
                    return False, "TotalSegmentator failed"
                
                # Step 4: Generate mesh
                if not self.generate_mesh_from_segmentation(segmentation_dir, output_file, organ):
                    return False, "Mesh generation failed"
            
            return True, "Pipeline completed successfully"
            
        except Exception as e:
            error_msg = f"Pipeline failed: {str(e)}"
            logger.error(error_msg)
            return False, error_msg

# Example usage
if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO)
    
    pipeline = MedicalImagingPipeline()
    
    # Test with mock data
    input_file = Path("test_scan.nii.gz")
    output_file = Path("test_heart_mesh.obj")
    
    success, message = pipeline.process_full_pipeline(input_file, output_file)
    print(f"Result: {success}, Message: {message}")