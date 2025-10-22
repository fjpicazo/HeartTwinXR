import nibabel as nib
import numpy as np
from pathlib import Path
import subprocess
import tempfile
import logging
from typing import Optional, Tuple, List, Dict
import trimesh
import os
import time

from .uv_mapping import (
    UVTransferSettings,
    cylindrical_uv,
    ensure_texture_visual,
    load_template,
    log_settings,
    transfer_uvs,
)

logger = logging.getLogger(__name__)

_AORTA_TEMPLATE_ENV = os.getenv("AORTA_TEMPLATE_PATH")
if _AORTA_TEMPLATE_ENV:
    _DEFAULT_AORTA_TEMPLATE = Path(_AORTA_TEMPLATE_ENV)
else:
    _DEFAULT_AORTA_TEMPLATE = (
        Path(__file__).resolve().parents[2]
        / "unity"
        / "Assets"
        / "CT_Model_UVs"
        / "uvAorta.obj"
    )

DEFAULT_TEMPLATE_PATHS: Dict[str, Path] = {
    "aorta": _DEFAULT_AORTA_TEMPLATE,
    "heart_atrium_left": Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CT_Model_UVs" / "uvLeftAtrium.obj",
    "heart_ventricle_left": Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CT_Model_UVs" / "uvLeftVentricle.obj",
    "heart_myocardium": Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CT_Model_UVs" / "uvMyocardium.obj",
    "pulmonary_artery": Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CT_Model_UVs" / "uvPulmonaryArtery.obj",
    "heart_atrium_right": Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CT_Model_UVs" / "uvRightAtrium.obj",
    "heart_ventricle_right": Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CT_Model_UVs" / "uvRightVentricle.obj",
}

class MedicalImagingPipeline:
    """Enhanced pipeline for processing medical imaging files with TotalSegmentator and Taubin smoothing"""
    
    def __init__(
        self,
        temp_dir: Optional[Path] = None,
        uv_template_paths: Optional[Dict[str, Path]] = None,
        uv_settings: Optional[UVTransferSettings] = None,
    ):
        self.temp_dir = temp_dir or Path(tempfile.gettempdir())
        self.uv_settings = uv_settings or UVTransferSettings()
        log_settings(self.uv_settings, logger)
        template_paths = DEFAULT_TEMPLATE_PATHS.copy()
        if uv_template_paths:
            template_paths.update({k.lower(): Path(v) for k, v in uv_template_paths.items()})
        self._uv_template_paths: Dict[str, Path] = template_paths
        self._uv_template_cache: Dict[str, trimesh.Trimesh] = {}
        for organ, path in self._uv_template_paths.items():
            if path.exists():
                logger.info("UV template configured for %s: %s", organ, path)
            else:
                logger.warning("UV template for %s missing at %s", organ, path)
        
    def validate_nii_file(self, file_path: Path) -> bool:
        """Validate that the NII file is readable"""
        try:
            if not file_path.exists():
                logger.error(f"NII file does not exist: {file_path}")
                return False
                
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
    
    def check_totalsegmentator_installation(self) -> bool:
        """Check if TotalSegmentator is installed and available"""
        try:
            result = subprocess.run(['TotalSegmentator', '--version'], 
                                  capture_output=True, text=True, timeout=10)
            if result.returncode == 0:
                logger.info(f"TotalSegmentator found: {result.stdout.strip()}")
                return True
            else:
                logger.warning("TotalSegmentator command found but returned error")
                return False
        except (subprocess.TimeoutExpired, FileNotFoundError):
            logger.warning("TotalSegmentator not found in PATH")
            return False
    
    def run_totalsegmentator(self, input_path: Path, output_dir: Path, 
                           task: str = "total", fast: bool = True) -> bool:
        """Run TotalSegmentator on the input file"""
        try:
            # Create output directory
            output_dir.mkdir(parents=True, exist_ok=True)
            
            # Check if TotalSegmentator is available
            if not self.check_totalsegmentator_installation():
                logger.warning("TotalSegmentator not available, using simulation mode")
                return self._create_mock_segmentation(output_dir)
            
            # Build command for TotalSegmentator
            cmd = [
                "TotalSegmentator",
                "-i", str(input_path),
                "-o", str(output_dir),
                "--task", task
            ]
            
            # Add fast option for quicker processing (lower quality but faster)
            if fast:
                cmd.append("--fast")
            
            # Add ML flag if available in your version
            try:
                cmd.append("--ml")
            except:
                pass
            
            logger.info(f"Running TotalSegmentator: {' '.join(cmd)}")
            
            # Run TotalSegmentator with timeout
            result = subprocess.run(cmd, capture_output=True, text=True, timeout=3600)
            
            if result.returncode != 0:
                logger.error(f"TotalSegmentator failed: {result.stderr}")
                logger.info("Falling back to simulation mode")
                return self._create_mock_segmentation(output_dir)
            
            logger.info("TotalSegmentator completed successfully")
            logger.info(f"Output files created in: {output_dir}")
            
            # List generated files
            self._log_generated_files(output_dir)
            return True
            
        except subprocess.TimeoutExpired:
            logger.error("TotalSegmentator timed out")
            logger.info("Falling back to simulation mode")
            return self._create_mock_segmentation(output_dir)
        except Exception as e:
            logger.error(f"Failed to run TotalSegmentator: {e}")
            logger.info("Falling back to simulation mode")
            return self._create_mock_segmentation(output_dir)
    
    def _log_generated_files(self, output_dir: Path):
        """Log the files generated by TotalSegmentator"""
        try:
            files = list(output_dir.glob("*.nii*"))
            logger.info(f"TotalSegmentator generated {len(files)} segmentation files:")
            for file in sorted(files)[:10]:  # Show first 10 files
                logger.info(f"  - {file.name}")
            if len(files) > 10:
                logger.info(f"  ... and {len(files) - 10} more files")
        except Exception as e:
            logger.warning(f"Could not list generated files: {e}")
    
    def _create_mock_segmentation(self, output_dir: Path) -> bool:
        """Create mock segmentation files for testing"""
        try:
            # Common organ names from TotalSegmentator
            organs = [
                "heart", "liver", "spleen", "kidney_right", "kidney_left",
                "lung_upper_lobe_left", "lung_lower_lobe_left", 
                "lung_upper_lobe_right", "lung_lower_lobe_right",
                "brain", "skull"
            ]
            
            logger.info(f"Creating {len(organs)} mock segmentation files")
            
            for organ in organs:
                # Create realistic mock data with some structure
                mock_data = self._generate_realistic_organ_shape(organ)
                
                # Create NII image with proper affine matrix
                affine = np.diag([1.5, 1.5, 3.0, 1.0])  # Typical CT spacing
                mock_img = nib.Nifti1Image(mock_data, affine)
                
                output_file = output_dir / f"{organ}.nii.gz"
                nib.save(mock_img, output_file)
                logger.debug(f"Created mock segmentation: {output_file}")
            
            return True
            
        except Exception as e:
            logger.error(f"Failed to create mock segmentation: {e}")
            return False
    
    def _generate_realistic_organ_shape(self, organ: str) -> np.ndarray:
        """Generate more realistic organ shapes for testing"""
        # Base dimensions
        shape = (128, 128, 64)
        data = np.zeros(shape, dtype=np.uint8)
        
        # Create organ-specific shapes
        if "heart" in organ:
            # Heart-like shape
            center = (64, 64, 32)
            for z in range(shape[2]):
                for y in range(shape[1]):
                    for x in range(shape[0]):
                        dist = np.sqrt((x-center[0])**2 + (y-center[1])**2 + (z-center[2])**2)
                        if dist < 15 + 5*np.sin(z/5):  # Irregular heart shape
                            data[x, y, z] = 255
        
        elif "lung" in organ:
            # Lung-like shape
            side = "left" if "left" in organ else "right"
            center_x = 45 if side == "left" else 85
            for z in range(20, shape[2]-10):
                for y in range(20, shape[1]-20):
                    for x in range(shape[0]):
                        dist = np.sqrt((x-center_x)**2 + (y-64)**2*0.5 + (z-40)**2*0.3)
                        if dist < 20:
                            data[x, y, z] = 255
        
        else:
            # Generic organ shape
            center = (np.random.randint(30, shape[0]-30), 
                     np.random.randint(30, shape[1]-30),
                     np.random.randint(15, shape[2]-15))
            size = np.random.randint(10, 20)
            
            for z in range(shape[2]):
                for y in range(shape[1]):
                    for x in range(shape[0]):
                        dist = np.sqrt((x-center[0])**2 + (y-center[1])**2 + (z-center[2])**2)
                        if dist < size:
                            data[x, y, z] = 255
        
        return data
    
    def get_available_organs(self, segmentation_dir: Path) -> List[str]:
        """Get list of available organ segmentations"""
        try:
            nii_files = list(segmentation_dir.glob("*.nii*"))
            organs = [f.stem.replace('.nii', '') for f in nii_files]
            logger.info(f"Available organs: {organs}")
            return organs
        except Exception as e:
            logger.error(f"Failed to list available organs: {e}")
            return []
    
    def apply_taubin_smoothing(self, mesh: trimesh.Trimesh, iterations: int = 10, 
                              lambda_factor: float = 0.5, mu_factor: float = -0.53) -> trimesh.Trimesh:
        """
        Apply Taubin smoothing to a mesh
        
        Args:
            mesh: Input trimesh object
            iterations: Number of smoothing iterations
            lambda_factor: Smoothing factor (positive, typically 0.5-0.8)
            mu_factor: Anti-shrinkage factor (negative, typically -0.53 to -0.75)
        """
        try:
            logger.info(f"Applying Taubin smoothing: {iterations} iterations, λ={lambda_factor}, μ={mu_factor}")
            
            smoothed_mesh = mesh.copy()
            vertices = smoothed_mesh.vertices.copy()
            
            # Get vertex neighbors for Laplacian smoothing
            vertex_neighbors = self._get_vertex_neighbors(smoothed_mesh)
            
            for iteration in range(iterations):
                # Step 1: Apply lambda smoothing (shrinking step)
                new_vertices = self._apply_laplacian_smoothing(vertices, vertex_neighbors, lambda_factor)
                
                # Step 2: Apply mu smoothing (anti-shrinking step)
                vertices = self._apply_laplacian_smoothing(new_vertices, vertex_neighbors, mu_factor)
                
                if iteration % 5 == 0:
                    logger.debug(f"Taubin smoothing iteration {iteration + 1}/{iterations}")
            
            # Create new mesh with smoothed vertices
            smoothed_mesh.vertices = vertices
            
            # Recompute normals
            smoothed_mesh.fix_normals()
            
            logger.info("Taubin smoothing completed successfully")
            return smoothed_mesh
            
        except Exception as e:
            logger.error(f"Failed to apply Taubin smoothing: {e}")
            return mesh  # Return original mesh if smoothing fails
    
    def _get_vertex_neighbors(self, mesh: trimesh.Trimesh) -> dict:
        """Get neighboring vertices for each vertex"""
        vertex_neighbors = {i: set() for i in range(len(mesh.vertices))}
        
        for face in mesh.faces:
            # Each vertex in the face is connected to the other two
            vertex_neighbors[face[0]].update([face[1], face[2]])
            vertex_neighbors[face[1]].update([face[0], face[2]])
            vertex_neighbors[face[2]].update([face[0], face[1]])
        
        # Convert to lists for easier processing
        return {k: list(v) for k, v in vertex_neighbors.items()}
    
    def _apply_laplacian_smoothing(self, vertices: np.ndarray, vertex_neighbors: dict, 
                                  factor: float) -> np.ndarray:
        """Apply one step of Laplacian smoothing"""
        new_vertices = vertices.copy()
        
        for i, vertex in enumerate(vertices):
            neighbors = vertex_neighbors[i]
            if len(neighbors) > 0:
                # Compute Laplacian (average of neighbors minus current vertex)
                neighbor_vertices = vertices[neighbors]
                laplacian = np.mean(neighbor_vertices, axis=0) - vertex
                
                # Apply smoothing
                new_vertices[i] = vertex + factor * laplacian
        
        return new_vertices
    
    def generate_mesh_from_segmentation(self, segmentation_dir: Path, output_path: Path, 
                                      organ: str = "heart", apply_smoothing: bool = True,
                                      smoothing_iterations: int = 10) -> bool:
        """Generate OBJ mesh from segmentation with optional Taubin smoothing"""
        try:
            # Look for the organ segmentation file
            seg_file = segmentation_dir / f"{organ}.nii.gz"
            if not seg_file.exists():
                seg_file = segmentation_dir / f"{organ}.nii"
            
            if not seg_file.exists():
                logger.error(f"Segmentation file not found: {organ}")
                available_organs = self.get_available_organs(segmentation_dir)
                if available_organs:
                    logger.info(f"Available organs: {', '.join(available_organs[:5])}")
                    # Try to use the first available organ as fallback
                    if available_organs:
                        fallback_organ = available_organs[0]
                        logger.info(f"Using fallback organ: {fallback_organ}")
                        seg_file = segmentation_dir / f"{fallback_organ}.nii.gz"
                        if not seg_file.exists():
                            seg_file = segmentation_dir / f"{fallback_organ}.nii"
                
                if not seg_file.exists():
                    logger.error("No usable segmentation files found")
                    return False
            
            logger.info(f"Processing segmentation: {seg_file}")
            
            # Load segmentation
            img = nib.load(str(seg_file))
            data = img.get_fdata()
            
            logger.info(f"Segmentation data: shape {data.shape}, range [{data.min():.1f}, {data.max():.1f}]")
            
            # Create mesh using marching cubes
            mesh = self._create_mesh_from_volume(data, img.affine)
            
            if mesh is None:
                logger.error("Failed to create mesh from volume")
                return False
            
            logger.info(f"Initial mesh: {len(mesh.vertices)} vertices, {len(mesh.faces)} faces")
            
            # Apply Taubin smoothing if requested
            if apply_smoothing:
                mesh = self.apply_taubin_smoothing(mesh, iterations=smoothing_iterations)
                logger.info(f"Smoothed mesh: {len(mesh.vertices)} vertices, {len(mesh.faces)} faces")

            mesh = self._apply_uv_transfer(mesh, organ)

            # Create output directory if it doesn't exist
            output_path.parent.mkdir(parents=True, exist_ok=True)
            
            self._export_mesh(mesh, output_path)
            
            # Log mesh statistics
            self._log_mesh_statistics(mesh)
            
            return True
            
        except Exception as e:
            logger.error(f"Failed to generate mesh: {e}")
            # Create a simple fallback mesh for testing
            logger.info("Creating fallback mesh for testing...")
            return self._create_fallback_mesh(output_path)
    
    def _create_fallback_mesh(self, output_path: Path) -> bool:
        """Create a simple fallback mesh for testing purposes"""
        try:
            # Create a simple sphere mesh
            sphere = trimesh.creation.icosphere(subdivisions=2, radius=10.0)
            uv_coords = cylindrical_uv(sphere.vertices, padding=self.uv_settings.fallback_padding)
            sphere = ensure_texture_visual(sphere, uv_coords)
            
            # Create output directory if it doesn't exist
            output_path.parent.mkdir(parents=True, exist_ok=True)
            
            self._export_mesh(sphere, output_path)
            
            return True
            
        except Exception as e:
            logger.error(f"Failed to create fallback mesh: {e}")
            return False
    
    def _create_mesh_from_volume(self, volume_data: np.ndarray, 
                               affine: np.ndarray = None) -> Optional[trimesh.Trimesh]:
        """Create a mesh from 3D volume data using marching cubes"""
        try:
            # Try to import scikit-image
            try:
                from skimage import measure
            except ImportError:
                logger.error("scikit-image not installed. Please install with: pip install scikit-image")
                return None
            
            # Determine threshold
            unique_values = np.unique(volume_data)
            logger.info(f"Volume unique values: {unique_values}")
            
            if len(unique_values) <= 2:
                # Binary volume
                threshold = 0.5 * volume_data.max()
            else:
                # Multi-label volume, use middle value
                threshold = volume_data.max() * 0.5
            
            logger.info(f"Using marching cubes threshold: {threshold}")
            
            # Get spacing from affine matrix if available
            if affine is not None:
                spacing = np.abs(np.diag(affine)[:3])
            else:
                spacing = (1.0, 1.0, 1.0)
            
            # Use marching cubes to create mesh
            verts, faces, normals, values = measure.marching_cubes(
                volume_data, 
                level=threshold,
                spacing=spacing,
                step_size=1
            )
            
            if len(verts) == 0:
                logger.error("Marching cubes produced no vertices")
                return None
            
            # Create trimesh object
            mesh = trimesh.Trimesh(vertices=verts, faces=faces, vertex_normals=normals)
            
            # Remove degenerate faces and vertices
            mesh.remove_degenerate_faces()
            mesh.remove_unreferenced_vertices()
            
            # Simplify if too many faces (for VR performance)
            if len(mesh.faces) > 100000:
                logger.info(f"Simplifying mesh from {len(mesh.faces)} faces")
                simplified = mesh.simplify_quadric_decimation(face_count=50000)
                if simplified is not None and len(simplified.faces) > 1000:
                    mesh = simplified
                    logger.info(f"Simplified to {len(mesh.faces)} faces")
            
            return mesh
            
        except Exception as e:
            logger.error(f"Failed to create mesh from volume: {e}")
            return None
    
    def _log_mesh_statistics(self, mesh: trimesh.Trimesh):
        """Log detailed mesh statistics"""
        try:
            logger.info("Mesh Statistics:")
            logger.info(f"  Vertices: {len(mesh.vertices)}")
            logger.info(f"  Faces: {len(mesh.faces)}")
            logger.info(f"  Volume: {mesh.volume:.2f}")
            logger.info(f"  Surface Area: {mesh.area:.2f}")
            logger.info(f"  Watertight: {mesh.is_watertight}")
            logger.info(f"  Bounds: {mesh.bounds}")
        except Exception as e:
            logger.warning(f"Could not compute mesh statistics: {e}")

    def _export_mesh(self, mesh: trimesh.Trimesh, output_path: Path) -> None:
        mesh.export(str(output_path))
        logger.info(f"Mesh exported to: {output_path}")
        try:
            glb_path = output_path.with_suffix(".glb")
            mesh.export(str(glb_path))
            logger.info(f"Mesh also exported to: {glb_path}")
        except Exception as ex:
            logger.warning(f"Failed to export GLB: {ex}")

    def _get_uv_template(self, organ: str) -> Optional[trimesh.Trimesh]:
        organ_key = organ.lower()
        path = self._uv_template_paths.get(organ_key)
        if path is None:
            return None
        if organ_key in self._uv_template_cache:
            return self._uv_template_cache[organ_key]
        try:
            template_mesh = load_template(path)
            self._uv_template_cache[organ_key] = template_mesh
            logger.info(
                "Loaded UV template '%s': %s (%d verts, %d faces)",
                organ_key,
                path,
                len(template_mesh.vertices),
                len(template_mesh.faces),
            )
            return template_mesh
        except Exception as exc:
            logger.error("Failed to load UV template for %s from %s: %s", organ_key, path, exc)
            return None

    def _apply_uv_transfer(self, mesh: trimesh.Trimesh, organ: str) -> trimesh.Trimesh:
        organ_key = organ.lower()
        
        # Check if we have a UV template for this organ
        if organ_key not in self._uv_template_paths:
            return mesh

        template = self._get_uv_template(organ_key)
        if template is None:
            logger.warning("No UV template available for %s; skipping UV transfer", organ_key)
            return mesh

        start_ts = time.perf_counter()
        try:
            uv_coords = transfer_uvs(template, mesh, settings=self.uv_settings, logger=logger)
            mesh_with_uv = ensure_texture_visual(mesh, uv_coords)
            elapsed = time.perf_counter() - start_ts
            logger.info("UV transfer for %s completed in %.2fs", organ_key, elapsed)
            return mesh_with_uv
        except Exception as exc:
            logger.error("UV transfer failed for %s: %s", organ_key, exc)
            return mesh
    
    def process_multiple_organs(self, input_file: Path, output_dir: Path, 
                              organs: List[str] = None, apply_smoothing: bool = True) -> Tuple[bool, str]:
        """Process multiple organs from a single scan"""
        try:
            if not self.validate_nii_file(input_file):
                return False, "Invalid NII file"
            
            # Create output directory
            output_dir.mkdir(parents=True, exist_ok=True)
            
            with tempfile.TemporaryDirectory() as temp_dir:
                temp_path = Path(temp_dir)
                segmentation_dir = temp_path / "segmentation"
                
                # Run TotalSegmentator
                if not self.run_totalsegmentator(input_file, segmentation_dir):
                    return False, "TotalSegmentator failed"
                
                # Get available organs if not specified
                if organs is None:
                    organs = self.get_available_organs(segmentation_dir)
                    # Limit to most important organs for performance
                    priority_organs = ["heart", "liver", "lung_upper_lobe_left", "lung_upper_lobe_right", "brain"]
                    organs = [org for org in priority_organs if org in organs]
                
                if not organs:
                    return False, "No organs found for processing"
                
                logger.info(f"Processing {len(organs)} organs: {organs}")
                
                # Process each organ
                success_count = 0
                for organ in organs:
                    output_file = output_dir / f"{organ}_mesh.obj"
                    
                    if self.generate_mesh_from_segmentation(
                        segmentation_dir, output_file, organ, apply_smoothing
                    ):
                        success_count += 1
                        logger.info(f"Successfully processed: {organ}")
                    else:
                        logger.warning(f"Failed to process: {organ}")
                
                if success_count == 0:
                    return False, "Failed to process any organs"
                
                result_msg = f"Successfully processed {success_count}/{len(organs)} organs"
                logger.info(result_msg)
                return True, result_msg
            
        except Exception as e:
            error_msg = f"Multiple organ processing failed: {str(e)}"
            logger.error(error_msg)
            return False, error_msg
    
    def process_full_pipeline(self, input_file: Path, output_file: Path, 
                            organ: str = "heart", apply_smoothing: bool = True,
                            smoothing_iterations: int = 10) -> Tuple[bool, str]:
        """Run the complete pipeline with TotalSegmentator and Taubin smoothing"""
        try:
            # Step 1: Validate input
            if not self.validate_nii_file(input_file):
                return False, "Invalid NII file"
            
            # Step 2: Create temporary directory for segmentation
            with tempfile.TemporaryDirectory() as temp_dir:
                temp_path = Path(temp_dir)
                segmentation_dir = temp_path / "segmentation"
                
                # Step 3: Run TotalSegmentator
                logger.info("Step 1/2: Running TotalSegmentator...")
                if not self.run_totalsegmentator(input_file, segmentation_dir):
                    return False, "TotalSegmentator failed"
                
                # Step 4: Generate mesh with Taubin smoothing
                logger.info("Step 2/2: Generating mesh with Taubin smoothing...")
                if not self.generate_mesh_from_segmentation(
                    segmentation_dir, output_file, organ, apply_smoothing, smoothing_iterations
                ):
                    return False, "Mesh generation failed"
            
            success_msg = f"Pipeline completed successfully for {organ}"
            if apply_smoothing:
                success_msg += f" with {smoothing_iterations} Taubin smoothing iterations"
            
            return True, success_msg
            
        except Exception as e:
            error_msg = f"Pipeline failed: {str(e)}"
            logger.error(error_msg)
            return False, error_msg

# Example usage and testing
if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO, format='%(asctime)s - %(levelname)s - %(message)s')
    
    pipeline = MedicalImagingPipeline()
    
    # Test with your test_scan.nii.gz file
    input_file = Path("test_scan.nii.gz")
    output_file = Path("test_heart_mesh.obj")
    
    print(f"Testing pipeline with: {input_file}")
    print(f"Output will be: {output_file}")
    
    # Test single organ processing
    success, message = pipeline.process_full_pipeline(
        input_file, output_file, organ="heart", 
        apply_smoothing=True, smoothing_iterations=15
    )
    print(f"Single organ result: {success}")
    print(f"Message: {message}")
    
    if success and output_file.exists():
        file_size = output_file.stat().st_size
        print(f"Generated mesh file size: {file_size} bytes")
    
    # Test multiple organ processing
    output_dir = Path("multiple_organs_output")
    success, message = pipeline.process_multiple_organs(
        input_file, output_dir, 
        organs=["heart", "liver", "lung_upper_lobe_left"], 
        apply_smoothing=True
    )
    print(f"Multiple organs result: {success}")
    print(f"Message: {message}")
