#!/usr/bin/env python3
"""
Test UV transfer integration in bodySegmentator
"""

import os
import sys
from pathlib import Path
import trimesh
import numpy as np

# Add the current directory to Python path
sys.path.insert(0, str(Path(__file__).parent))

from bodySegmentator import apply_uv_transfer

def test_uv_integration():
    """Test UV transfer integration with a simple mesh"""
    
    print("🧪 Testing UV transfer integration in bodySegmentator...")
    
    # Create a simple test mesh (cylinder)
    test_mesh = trimesh.creation.cylinder(radius=1.0, height=2.0, sections=16)
    print(f"✅ Created test mesh: {len(test_mesh.vertices)} vertices, {len(test_mesh.faces)} faces")
    
    # Test UV transfer on aorta
    print("🔄 Testing UV transfer on aorta...")
    result_mesh = apply_uv_transfer(test_mesh, "aorta")
    
    # Check if UV coordinates were added
    has_uv = result_mesh.visual.uv is not None
    print(f"   UV coordinates applied: {'✅ Yes' if has_uv else '❌ No'}")
    
    if has_uv:
        uv_coords = result_mesh.visual.uv
        print(f"   UV range: U=[{uv_coords[:, 0].min():.3f}, {uv_coords[:, 0].max():.3f}], V=[{uv_coords[:, 1].min():.3f}, {uv_coords[:, 1].max():.3f}]")
        print(f"   Valid UVs: {np.isfinite(uv_coords).all()}")
        
        # Export test result
        output_path = "test_uv_integration_result.obj"
        result_mesh.export(output_path, file_type="obj", include_normals=True, include_texture=True)
        print(f"💾 Test result exported to: {output_path}")
        
        return True
    else:
        print("❌ UV transfer failed")
        return False

if __name__ == "__main__":
    success = test_uv_integration()
    if success:
        print("✅ UV transfer integration test passed!")
    else:
        print("❌ UV transfer integration test failed!")