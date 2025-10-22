#!/usr/bin/env python3
"""
Test UV transfer specifically for aorta in the pipeline
"""

import sys
from pathlib import Path
import trimesh
import numpy as np
import logging

# Add the current directory to Python path
sys.path.insert(0, str(Path(__file__).parent))

from api.pipeline import MedicalImagingPipeline, UVTransferSettings

# Set up logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

def test_aorta_uv_pipeline():
    """Test UV transfer specifically for aorta in the pipeline"""
    
    print("🔄 Testing UV transfer for aorta in pipeline...")
    
    # Initialize pipeline with UV settings
    uv_settings = UVTransferSettings(
        align_scale=True,
        max_projection_error=2.0,
        normal_retry_offset=1.0,
        fallback_padding=0.01,
        clamp_epsilon=1e-4
    )
    
    pipeline = MedicalImagingPipeline(
        uv_template_paths={"aorta": Path("../unity/Assets/CT_Model_UVs/uvAorta.obj")},
        uv_settings=uv_settings
    )
    
    print("✅ Pipeline initialized with UV transfer settings")
    
    # Create a mock aorta segmentation
    print("📝 Creating mock aorta segmentation...")
    temp_dir = Path("temp_aorta_test")
    temp_dir.mkdir(exist_ok=True)
    
    # Create a simple aorta-like shape (cylinder)
    aorta_mesh = trimesh.creation.cylinder(radius=1.0, height=4.0, sections=32)
    
    # Export as OBJ for testing
    aorta_path = temp_dir / "aorta.obj"
    aorta_mesh.export(str(aorta_path))
    
    print(f"✅ Mock aorta mesh created: {aorta_path}")
    print(f"   Vertices: {len(aorta_mesh.vertices)}")
    print(f"   Faces: {len(aorta_mesh.faces)}")
    
    # Test UV transfer directly on the aorta mesh
    print("🔄 Testing UV transfer on aorta mesh...")
    
    try:
        # Load the template
        template_path = Path("../unity/Assets/CT_Model_UVs/uvAorta.obj")
        if not template_path.exists():
            print(f"❌ Template not found: {template_path}")
            return False
        
        # Apply UV transfer
        result_mesh = pipeline._apply_uv_transfer(aorta_mesh, "aorta")
        
        # Check if UVs were applied
        has_uv = result_mesh.visual.uv is not None
        print(f"   UV coordinates applied: {'✅ Yes' if has_uv else '❌ No'}")
        
        if has_uv:
            uv_coords = result_mesh.visual.uv
            print(f"   UV range: U=[{uv_coords[:, 0].min():.3f}, {uv_coords[:, 0].max():.3f}], V=[{uv_coords[:, 1].min():.3f}, {uv_coords[:, 1].max():.3f}]")
            print(f"   Valid UVs: {np.isfinite(uv_coords).all()}")
            
            # Export the result
            output_path = temp_dir / "aorta_with_uvs.obj"
            result_mesh.export(str(output_path))
            print(f"💾 Result exported to: {output_path}")
            
            return True
        else:
            print("❌ UV transfer failed - no UV coordinates found")
            return False
            
    except Exception as e:
        print(f"❌ UV transfer test failed: {e}")
        import traceback
        traceback.print_exc()
        return False
    
    finally:
        # Clean up
        import shutil
        if temp_dir.exists():
            shutil.rmtree(temp_dir)

if __name__ == "__main__":
    success = test_aorta_uv_pipeline()
    sys.exit(0 if success else 1)