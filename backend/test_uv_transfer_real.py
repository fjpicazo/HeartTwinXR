#!/usr/bin/env python3
"""
Test UV transfer with real aorta meshes from Editor_CT_Models
"""

import sys
from pathlib import Path
import trimesh
import numpy as np
import logging

# Add the current directory to Python path
sys.path.insert(0, str(Path(__file__).parent))

from api.uv_mapping import transfer_uvs, UVTransferSettings, load_template, ensure_texture_visual

# Set up logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

def test_real_aorta_uv_transfer():
    """Test UV transfer with real aorta meshes"""
    
    # Paths
    template_path = Path("../unity/Assets/CT_Model_UVs/uvAorta.obj")
    patient_path = Path("../Editor_CT_Models/aorta.obj")
    output_path = Path("test_aorta_with_uvs.obj")
    
    print(f"🔍 Testing UV transfer with real aorta meshes...")
    print(f"📁 Template: {template_path}")
    print(f"📁 Patient: {patient_path}")
    
    # Check if files exist
    if not template_path.exists():
        print(f"❌ Template file not found: {template_path}")
        return False
    
    if not patient_path.exists():
        print(f"❌ Patient file not found: {patient_path}")
        return False
    
    try:
        # Load template (should have UVs)
        print("📥 Loading template mesh...")
        template = load_template(template_path)
        print(f"✅ Template loaded: {len(template.vertices)} vertices, {len(template.faces)} faces")
        print(f"   UV coordinates: {template.visual.uv is not None}")
        if template.visual.uv is not None:
            print(f"   UV range: U=[{template.visual.uv[:, 0].min():.3f}, {template.visual.uv[:, 0].max():.3f}], V=[{template.visual.uv[:, 1].min():.3f}, {template.visual.uv[:, 1].max():.3f}]")
        
        # Load patient mesh (no UVs)
        print("📥 Loading patient mesh...")
        patient = trimesh.load(str(patient_path), force="mesh")
        print(f"✅ Patient loaded: {len(patient.vertices)} vertices, {len(patient.faces)} faces")
        print(f"   UV coordinates: {patient.visual.uv is not None}")
        
        # Configure UV transfer settings
        settings = UVTransferSettings(
            align_scale=True,
            max_projection_error=2.0,  # More lenient for real meshes
            normal_retry_offset=1.0,
            fallback_padding=0.01,
            clamp_epsilon=1e-4
        )
        
        print("🔄 Transferring UVs...")
        uv_coords = transfer_uvs(template, patient, settings=settings, logger=logger)
        
        print(f"✅ UV transfer completed!")
        print(f"   UV coordinates shape: {uv_coords.shape}")
        print(f"   UV range: U=[{uv_coords[:, 0].min():.3f}, {uv_coords[:, 0].max():.3f}], V=[{uv_coords[:, 1].min():.3f}, {uv_coords[:, 1].max():.3f}]")
        print(f"   Valid UVs: {np.isfinite(uv_coords).all()}")
        
        # Apply UVs to patient mesh
        patient_with_uv = ensure_texture_visual(patient, uv_coords)
        
        # Export result
        print(f"💾 Exporting result to: {output_path}")
        patient_with_uv.export(str(output_path))
        
        print("✅ Test completed successfully!")
        return True
        
    except Exception as e:
        print(f"❌ Test failed: {e}")
        import traceback
        traceback.print_exc()
        return False

if __name__ == "__main__":
    success = test_real_aorta_uv_transfer()
    sys.exit(0 if success else 1)