import numpy as np
import pytest
import trimesh

from backend.api.uv_mapping import (
    UVTransferSettings,
    _apply_alignment,
    _compute_alignment,
    cylindrical_uv,
    ensure_texture_visual,
    transfer_uvs,
)


@pytest.fixture(scope="module")
def template_cylinder() -> trimesh.Trimesh:
    mesh = trimesh.creation.cylinder(radius=1.2, height=6.0, sections=96)
    uv = cylindrical_uv(mesh.vertices, padding=0.02)
    return ensure_texture_visual(mesh, uv)


def _create_patient_from_template(template: trimesh.Trimesh, noise: float = 0.06) -> trimesh.Trimesh:
    rng = np.random.default_rng(42)
    vertices = template.vertices.copy()
    normals = template.vertex_normals.copy()
    offsets = rng.normal(scale=noise, size=(len(template.vertices),))
    vertices = vertices + normals * offsets[:, None]
    return trimesh.Trimesh(vertices=vertices, faces=template.faces.copy(), process=False)


def test_transfer_uvs_produces_valid_uv(template_cylinder: trimesh.Trimesh):
    patient = _create_patient_from_template(template_cylinder)
    settings = UVTransferSettings(max_projection_error=0.8, normal_retry_offset=0.75)
    uv = transfer_uvs(template_cylinder, patient, settings=settings)

    assert uv.shape == (len(patient.vertices), 2)
    assert np.isfinite(uv).all()
    assert uv.min() >= -settings.clamp_epsilon - 1e-6
    assert uv.max() <= 1 + settings.clamp_epsilon + 1e-6

    faces_uv = uv[patient.faces]
    uv_edges1 = faces_uv[:, 1] - faces_uv[:, 0]
    uv_edges2 = faces_uv[:, 2] - faces_uv[:, 0]
    areas = 0.5 * np.abs(np.cross(uv_edges1, uv_edges2))
    positive_ratio = np.count_nonzero(areas > 1e-8) / len(areas)
    assert positive_ratio > 0.6


def test_transfer_uvs_triggers_fallback_and_respects_padding(template_cylinder: trimesh.Trimesh):
    patient = _create_patient_from_template(template_cylinder)
    patient.vertices[:50] += np.array([4.5, 0.0, 0.0])

    settings = UVTransferSettings(
        max_projection_error=0.05,
        fallback_padding=0.05,
        relax_fallback_iterations=0,
        normal_retry_offset=0.5,
    )

    uv, debug = transfer_uvs(template_cylinder, patient, settings=settings, return_debug=True)
    fallback_mask = debug["fallback_mask"]
    assert fallback_mask.sum() > 0

    assert uv.min() >= -settings.clamp_epsilon - 1e-6
    assert uv.max() <= 1 + settings.clamp_epsilon + 1e-6

    alignment = _compute_alignment(template_cylinder, patient, settings)
    aligned_vertices = _apply_alignment(patient.vertices, alignment)
    expected_uv = cylindrical_uv(aligned_vertices, padding=settings.fallback_padding)
    assert np.allclose(uv[fallback_mask], expected_uv[fallback_mask], atol=1e-5)
