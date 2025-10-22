#!/usr/bin/env python3
"""
Verify UV coordinates are properly exported to Unity-compatible formats
"""

import sys
from pathlib import Path
import trimesh
import numpy as np

# Add the current directory to Python path
sys.path.insert(0, str(Path(__file__).parent))

from api.uv_mapping import transfer_uvs, UVTransferSettings, load_template, ensure_texture_visual

def test_unity_export():
    """Test UV coordinates export to Unity-compatible formats"""
    
    print("🎮 Testing Unity-compatible UV export...")
    
    # Load template and patient
    template_path = Path("../unity/Assets/CT_Model_UVs/uvAorta.obj")
    patient_path = Path("../Editor_CT_Models/aorta.obj")
    
    if not template_path.exists() or not patient_path.exists():
        print("❌ Required files not found")
        return False
    
    try:
        # Load meshes
        template = load_template(template_path)
        patient = trimesh.load(str(patient_path), force="mesh")
        
        # Apply UV transfer
        settings = UVTransferSettings(
            align_scale=True,
            max_projection_error=2.0,
            normal_retry_offset=1.0,
            fallback_padding=0.01,
            clamp_epsilon=1e-4
        )
        
        uv_coords = transfer_uvs(template, patient, settings=settings)
        patient_with_uv = ensure_texture_visual(patient, uv_coords)
        
        print("✅ UV transfer completed")
        print(f"   UV coordinates shape: {uv_coords.shape}")
        print(f"   UV range: U=[{uv_coords[:, 0].min():.3f}, {uv_coords[:, 0].max():.3f}], V=[{uv_coords[:, 1].min():.3f}, {uv_coords[:, 1].max():.3f}]")
        
        # Test different export formats
        output_dir = Path("unity_export_test")
        output_dir.mkdir(exist_ok=True)
        
        formats_to_test = [
            ("obj", "aorta_with_uvs.obj"),
            ("glb", "aorta_with_uvs.glb"),
            ("ply", "aorta_with_uvs.ply"),
            ("stl", "aorta_with_uvs.stl")
        ]
        
        print("\n📤 Testing export formats:")
        
        for format_name, filename in formats_to_test:
            try:
                output_path = output_dir / filename
                patient_with_uv.export(str(output_path))
                
                # Check if file was created and has reasonable size
                file_size = output_path.stat().st_size
                print(f"   ✅ {format_name.upper()}: {filename} ({file_size:,} bytes)")
                
                # For OBJ files, check if UV coordinates are in the file
                if format_name == "obj":
                    with open(output_path, 'r') as f:
                        content = f.read()
                        vt_lines = [line for line in content.split('\n') if line.startswith('vt ')]
                        print(f"      UV texture coordinates: {len(vt_lines)} lines")
                        
                        # Check if UV coordinates are in valid range
                        if vt_lines:
                            uv_values = []
                            for line in vt_lines:
                                parts = line.split()
                                if len(parts) >= 3:
                                    u, v = float(parts[1]), float(parts[2])
                                    uv_values.extend([u, v])
                            
                            if uv_values:
                                uv_array = np.array(uv_values)
                                print(f"      UV range in file: U=[{uv_array[::2].min():.3f}, {uv_array[::2].max():.3f}], V=[{uv_array[1::2].min():.3f}, {uv_array[1::2].max():.3f}]")
                
            except Exception as e:
                print(f"   ❌ {format_name.upper()}: {e}")
        
        # Test loading the exported OBJ back to verify UVs are preserved
        print("\n🔄 Testing UV preservation in exported OBJ:")
        exported_obj = output_dir / "aorta_with_uvs.obj"
        if exported_obj.exists():
            try:
                loaded_mesh = trimesh.load(str(exported_obj), force="mesh")
                has_uv = loaded_mesh.visual.uv is not None
                print(f"   UV coordinates preserved: {'✅ Yes' if has_uv else '❌ No'}")
                
                if has_uv:
                    loaded_uv = loaded_mesh.visual.uv
                    print(f"   Loaded UV range: U=[{loaded_uv[:, 0].min():.3f}, {loaded_uv[:, 0].max():.3f}], V=[{loaded_uv[:, 1].min():.3f}, {loaded_uv[:, 1].max():.3f}]")
                    print(f"   UV coordinates match: {np.allclose(uv_coords, loaded_uv, atol=1e-6)}")
                
            except Exception as e:
                print(f"   ❌ Error loading exported OBJ: {e}")
        
        # Check Unity-specific requirements
        print("\n🎮 Unity compatibility check:")
        
        # Check if UV coordinates are in [0,1] range (Unity requirement)
        uv_in_range = np.all((uv_coords >= 0) & (uv_coords <= 1))
        print(f"   UV coordinates in [0,1] range: {'✅ Yes' if uv_in_range else '❌ No'}")
        
        # Check if mesh is watertight (good for Unity)
        is_watertight = patient_with_uv.is_watertight
        print(f"   Mesh is watertight: {'✅ Yes' if is_watertight else '❌ No'}")
        
        # Check vertex count (Unity performance consideration)
        vertex_count = len(patient_with_uv.vertices)
        print(f"   Vertex count: {vertex_count:,}")
        if vertex_count > 100000:
            print("   ⚠️  High vertex count - consider LOD for Unity performance")
        else:
            print("   ✅ Reasonable vertex count for Unity")
        
        print(f"\n💾 All test files saved to: {output_dir.absolute()}")
        return True
        
    except Exception as e:
        print(f"❌ Unity export test failed: {e}")
        import traceback
        traceback.print_exc()
        return False

if __name__ == "__main__":
    success = test_unity_export()
    sys.exit(0 if success else 1)