#!/usr/bin/env python3
"""
Test all UV templates are working correctly
"""

import os
import sys
from pathlib import Path
import trimesh
import numpy as np

# Add the current directory to Python path
sys.path.insert(0, str(Path(__file__).parent))

from bodySegmentator import apply_uv_transfer

def test_all_uv_templates():
    """Test UV transfer for all available organ templates"""
    
    print("🧪 Testing all UV templates...")
    
    # Create a simple test mesh (cylinder)
    test_mesh = trimesh.creation.cylinder(radius=1.0, height=2.0, sections=16)
    print(f"✅ Created test mesh: {len(test_mesh.vertices)} vertices, {len(test_mesh.faces)} faces")
    
    # Test all organ types
    organs_to_test = [
        "aorta",
        "heart_atrium_left", 
        "heart_ventricle_left",
        "heart_myocardium",
        "pulmonary_artery",
        "heart_atrium_right",
        "heart_ventricle_right"
    ]
    
    results = {}
    
    for organ in organs_to_test:
        print(f"\n🔄 Testing UV transfer for {organ}...")
        
        try:
            result_mesh = apply_uv_transfer(test_mesh, organ)
            
            # Check if UV coordinates were added
            has_uv = result_mesh.visual.uv is not None
            results[organ] = {
                "success": has_uv,
                "uv_applied": has_uv
            }
            
            if has_uv:
                uv_coords = result_mesh.visual.uv
                print(f"   ✅ UV coordinates applied")
                print(f"   UV range: U=[{uv_coords[:, 0].min():.3f}, {uv_coords[:, 0].max():.3f}], V=[{uv_coords[:, 1].min():.3f}, {uv_coords[:, 1].max():.3f}]")
                
                # Export test result
                output_path = f"test_uv_{organ.replace('_', '_')}_result.obj"
                result_mesh.export(output_path, file_type="obj", include_normals=True, include_texture=True)
                print(f"   💾 Exported to: {output_path}")
            else:
                print(f"   ⚠️ No UV coordinates applied")
                
        except Exception as e:
            print(f"   ❌ Error: {e}")
            results[organ] = {
                "success": False,
                "error": str(e)
            }
    
    # Summary
    print(f"\n📊 Test Results Summary:")
    print(f"{'='*50}")
    
    successful = 0
    for organ, result in results.items():
        status = "✅ SUCCESS" if result["success"] else "❌ FAILED"
        print(f"{organ:25} : {status}")
        if result["success"]:
            successful += 1
    
    print(f"{'='*50}")
    print(f"Successful: {successful}/{len(organs_to_test)} organs")
    
    return successful == len(organs_to_test)

if __name__ == "__main__":
    success = test_all_uv_templates()
    if success:
        print("\n🎉 All UV templates are working correctly!")
    else:
        print("\n⚠️ Some UV templates had issues - check the output above")