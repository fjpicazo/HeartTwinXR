#!/usr/bin/env python3
"""
Visual verification script to compare before/after UV mapping
"""

import sys
from pathlib import Path
import trimesh
import numpy as np
import matplotlib.pyplot as plt
from mpl_toolkits.mplot3d import Axes3D

# Add the current directory to Python path
sys.path.insert(0, str(Path(__file__).parent))

from api.uv_mapping import transfer_uvs, UVTransferSettings, load_template, ensure_texture_visual

def visualize_uv_mapping():
    """Create visual comparison of UV mapping"""
    
    # Paths
    template_path = Path("../unity/Assets/CT_Model_UVs/uvAorta.obj")
    patient_path = Path("../Editor_CT_Models/aorta.obj")
    result_path = Path("test_aorta_with_uvs.obj")
    
    print("🎨 Creating visual verification of UV mapping...")
    
    # Load meshes
    template = load_template(template_path)
    patient = trimesh.load(str(patient_path), force="mesh")
    
    if result_path.exists():
        result = trimesh.load(str(result_path), force="mesh")
    else:
        print("❌ Result file not found. Run test_uv_transfer_real.py first.")
        return False
    
    # Create figure with subplots
    fig = plt.figure(figsize=(20, 12))
    
    # 1. Template mesh with UVs
    ax1 = fig.add_subplot(2, 3, 1, projection='3d')
    template_vertices = template.vertices
    template_uv = template.visual.uv
    
    # Color vertices by UV coordinates
    colors = plt.cm.viridis(template_uv[:, 0])  # Use U coordinate for coloring
    ax1.scatter(template_vertices[:, 0], template_vertices[:, 1], template_vertices[:, 2], 
                c=colors, s=1, alpha=0.6)
    ax1.set_title('Template Mesh (with UVs)\nColored by U coordinate')
    ax1.set_xlabel('X')
    ax1.set_ylabel('Y')
    ax1.set_zlabel('Z')
    
    # 2. Patient mesh without UVs
    ax2 = fig.add_subplot(2, 3, 2, projection='3d')
    patient_vertices = patient.vertices
    ax2.scatter(patient_vertices[:, 0], patient_vertices[:, 1], patient_vertices[:, 2], 
                c='lightblue', s=1, alpha=0.6)
    ax2.set_title('Patient Mesh (no UVs)\nUniform color')
    ax2.set_xlabel('X')
    ax2.set_ylabel('Y')
    ax2.set_zlabel('Z')
    
    # 3. Patient mesh with transferred UVs
    ax3 = fig.add_subplot(2, 3, 3, projection='3d')
    result_uv = result.visual.uv
    result_vertices = result.vertices
    colors_result = plt.cm.viridis(result_uv[:, 0])  # Use U coordinate for coloring
    ax3.scatter(result_vertices[:, 0], result_vertices[:, 1], result_vertices[:, 2], 
                c=colors_result, s=1, alpha=0.6)
    ax3.set_title('Patient Mesh (with transferred UVs)\nColored by U coordinate')
    ax3.set_xlabel('X')
    ax3.set_ylabel('Y')
    ax3.set_zlabel('Z')
    
    # 4. UV coordinate distribution - Template
    ax4 = fig.add_subplot(2, 3, 4)
    ax4.scatter(template_uv[:, 0], template_uv[:, 1], c='blue', s=1, alpha=0.6)
    ax4.set_title('Template UV Distribution')
    ax4.set_xlabel('U coordinate')
    ax4.set_ylabel('V coordinate')
    ax4.set_xlim(0, 1)
    ax4.set_ylim(0, 1)
    ax4.grid(True, alpha=0.3)
    
    # 5. UV coordinate distribution - Result
    ax5 = fig.add_subplot(2, 3, 5)
    ax5.scatter(result_uv[:, 0], result_uv[:, 1], c='red', s=1, alpha=0.6)
    ax5.set_title('Transferred UV Distribution')
    ax5.set_xlabel('U coordinate')
    ax5.set_ylabel('V coordinate')
    ax5.set_xlim(0, 1)
    ax5.set_ylim(0, 1)
    ax5.grid(True, alpha=0.3)
    
    # 6. UV coordinate comparison
    ax6 = fig.add_subplot(2, 3, 6)
    ax6.scatter(template_uv[:, 0], template_uv[:, 1], c='blue', s=1, alpha=0.3, label='Template')
    ax6.scatter(result_uv[:, 0], result_uv[:, 1], c='red', s=1, alpha=0.3, label='Transferred')
    ax6.set_title('UV Distribution Comparison')
    ax6.set_xlabel('U coordinate')
    ax6.set_ylabel('V coordinate')
    ax6.set_xlim(0, 1)
    ax6.set_ylim(0, 1)
    ax6.legend()
    ax6.grid(True, alpha=0.3)
    
    plt.tight_layout()
    plt.savefig('uv_transfer_visualization.png', dpi=300, bbox_inches='tight')
    print("💾 Visualization saved as: uv_transfer_visualization.png")
    
    # Print statistics
    print("\n📊 UV Transfer Statistics:")
    print(f"Template UV range: U=[{template_uv[:, 0].min():.3f}, {template_uv[:, 0].max():.3f}], V=[{template_uv[:, 1].min():.3f}, {template_uv[:, 1].max():.3f}]")
    print(f"Result UV range: U=[{result_uv[:, 0].min():.3f}, {result_uv[:, 0].max():.3f}], V=[{result_uv[:, 1].min():.3f}, {result_uv[:, 1].max():.3f}]")
    print(f"Valid UVs: {np.isfinite(result_uv).all()}")
    print(f"UV coverage: {np.sum((result_uv >= 0) & (result_uv <= 1)) / (len(result_uv) * 2) * 100:.1f}%")
    
    plt.show()
    return True

if __name__ == "__main__":
    try:
        success = visualize_uv_mapping()
        sys.exit(0 if success else 1)
    except ImportError as e:
        print(f"❌ Missing dependency: {e}")
        print("Install with: pip install matplotlib")
        sys.exit(1)