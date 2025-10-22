"""Utilities for transferring UV coordinates from a canonical template mesh.

The module provides deterministic UV transfer that aligns a canonical template
(aorta with high-quality UV0) with a patient-specific mesh and then projects
UV coordinates onto the patient mesh. The implementation favours predictable
results and minimal dependencies so it can run as part of the offline backend
pipeline prior to export and texture baking.
"""

from __future__ import annotations

import dataclasses
import logging
from dataclasses import dataclass
from pathlib import Path
from typing import Optional, Tuple

import numpy as np
import trimesh

_LOGGER = logging.getLogger(__name__)

_EPS = 1e-8


@dataclass(frozen=True)
class UVTransferSettings:
    """Configuration knobs for UV transfer.

    Attributes:
        align_scale: Whether to scale the patient mesh to match the template's
            average radius before projection. Disable if meshes are already in
            the same world scale.
        normal_retry_offset: Distance (in mesh units) to step along the aligned
            vertex normal when retrying projections that initially land on the
            wrong side of a thin wall.
        normal_retry_iterations: Number of extra projection attempts when the
            template face normal opposes the patient normal.
        max_projection_error: Vertices with a projection error larger than this
            threshold fall back to a procedural unwrap.
        dot_threshold: Minimum allowed dot product between aligned patient
            normals and template face normals. Below this value the projection
            is retried using the bias defined above.
        fallback_padding: UV padding applied during fallback unwrap to keep
            space for mip-mapping.
        clamp_epsilon: Final clamp margin applied to UVs to keep them in a safe
            [0 - ε, 1 + ε] interval without collapsing seam detail.
        relax_fallback_iterations: Number of Laplacian relax iterations applied
            only on fallback vertices so their UVs blend with neighbours.
    """

    align_scale: bool = True
    normal_retry_offset: float = 1.5
    normal_retry_iterations: int = 2
    max_projection_error: float = 4.0
    dot_threshold: float = -0.1
    fallback_padding: float = 0.01
    clamp_epsilon: float = 1e-4
    relax_fallback_iterations: int = 1


@dataclass(frozen=True)
class AlignmentResult:
    rotation: np.ndarray  # (3, 3)
    template_centroid: np.ndarray  # (3,)
    patient_centroid: np.ndarray  # (3,)
    scale: float


def _principal_axes(points: np.ndarray) -> np.ndarray:
    cov = np.cov(points.T)
    eig_vals, eig_vecs = np.linalg.eigh(cov)
    order = np.argsort(eig_vals)[::-1]
    eig_vecs = eig_vecs[:, order]
    if np.linalg.det(eig_vecs) < 0:
        eig_vecs[:, -1] *= -1.0
    return eig_vecs


def _compute_alignment(template: trimesh.Trimesh, patient: trimesh.Trimesh, settings: UVTransferSettings) -> AlignmentResult:
    template_vertices = template.vertices
    patient_vertices = patient.vertices

    template_centroid = template_vertices.mean(axis=0)
    patient_centroid = patient_vertices.mean(axis=0)

    template_axes = _principal_axes(template_vertices - template_centroid)
    patient_axes = _principal_axes(patient_vertices - patient_centroid)

    rotation = template_axes @ patient_axes.T
    if np.linalg.det(rotation) < 0:
        rotation[:, -1] *= -1.0

    scale = 1.0
    if settings.align_scale:
        template_rms = np.sqrt(np.mean(np.sum((template_vertices - template_centroid) ** 2, axis=1)))
        patient_rms = np.sqrt(np.mean(np.sum((patient_vertices - patient_centroid) ** 2, axis=1)))
        if patient_rms > _EPS:
            scale = template_rms / patient_rms

    return AlignmentResult(rotation=rotation, template_centroid=template_centroid, patient_centroid=patient_centroid, scale=scale)


def _apply_alignment(vertices: np.ndarray, alignment: AlignmentResult) -> np.ndarray:
    centered = vertices - alignment.patient_centroid
    aligned = (centered * alignment.scale) @ alignment.rotation.T + alignment.template_centroid
    return aligned


def _rotate_normals(normals: np.ndarray, alignment: AlignmentResult) -> np.ndarray:
    rotated = normals @ alignment.rotation.T
    norms = np.linalg.norm(rotated, axis=1, keepdims=True) + _EPS
    return rotated / norms

def _closest_point_kdtree(template: trimesh.Trimesh, points: np.ndarray, k: int = 8) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    triangles = template.triangles
    centroids = template.triangles_center
    
    # Use scipy's spatial KDTree instead of trimesh's
    from scipy.spatial import cKDTree
    tree = cKDTree(centroids)
    closest_points = np.zeros_like(points)
    distances = np.zeros(len(points))
    face_ids = np.full(len(points), -1, dtype=np.int64)

    for idx, point in enumerate(points):
        _, candidate_idx = tree.query(point, k=min(k, len(triangles)))
        candidate_idx = np.atleast_1d(candidate_idx)
        tri_candidates = triangles[candidate_idx]
        repeated = np.repeat(point.reshape(1, 3), len(candidate_idx), axis=0)
        candidate_points = trimesh.proximity.closest_point(tri_candidates, repeated)
        diff = candidate_points - repeated
        dist_sq = np.einsum("ij,ij->i", diff, diff)
        best_local = int(np.argmin(dist_sq))
        best_face = int(candidate_idx[best_local])
        face_ids[idx] = best_face
        distances[idx] = np.sqrt(dist_sq[best_local])
        closest_points[idx] = candidate_points[best_local]

    return closest_points, distances, face_ids


def _project_onto_template(
    template: trimesh.Trimesh,
    aligned_vertices: np.ndarray,
    aligned_normals: np.ndarray,
    settings: UVTransferSettings,
    logger: logging.Logger,
) -> Tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Project aligned vertices onto template surface.

    Returns:
        uv_coords: (N, 2) float array of transferred UVs. Invalid rows contain
            NaNs and will be post-processed by the caller.
        distances: (N,) projection distances.
        face_indices: (N,) template face indices used for the UV transfer.
    """

    prox = None
    try:
        prox = trimesh.proximity.ProximityQuery(template)
        closest_points, distances, face_ids = prox.on_surface(aligned_vertices)
    except (ModuleNotFoundError, AttributeError):
        logger.warning(
            "UV transfer: rtree module not available, using KD-tree closest point search"
        )
        closest_points, distances, face_ids = _closest_point_kdtree(template, aligned_vertices)

    triangles = template.triangles[face_ids.clip(min=0)]
    bary = trimesh.triangles.points_to_barycentric(triangles, closest_points)

    uv_faces = template.visual.uv[template.faces[face_ids.clip(min=0)]]
    uv_coords = np.einsum("nij,ni->nj", uv_faces, bary)

    face_normals = template.face_normals[face_ids.clip(min=0)]
    dot = np.einsum("ij,ij->i", face_normals, aligned_normals)

    needs_retry = (dot < settings.dot_threshold) & (face_ids >= 0)
    distances = distances.copy()

    if np.any(needs_retry):
        logger.debug("UV transfer: retrying %d projections using normal bias", int(needs_retry.sum()))
        candidates = []
        for direction in (1.0, -1.0):
            offset_vertices = aligned_vertices[needs_retry] + aligned_normals[needs_retry] * (settings.normal_retry_offset * direction)
            closest_alt, dist_alt, face_alt = prox.on_surface(offset_vertices)
            triangles_alt = template.triangles[face_alt.clip(min=0)]
            bary_alt = trimesh.triangles.points_to_barycentric(triangles_alt, closest_alt)
            uv_alt = np.einsum("nij,ni->nj", template.visual.uv[template.faces[face_alt.clip(min=0)]], bary_alt)
            face_normals_alt = template.face_normals[face_alt.clip(min=0)]
            dot_alt = np.einsum("ij,ij->i", face_normals_alt, aligned_normals[needs_retry])
            candidates.append((uv_alt, dist_alt, face_alt, dot_alt))

        best_uv = uv_coords[needs_retry]
        best_face = face_ids[needs_retry]
        best_dist = distances[needs_retry]
        best_dot = dot[needs_retry]

        for uv_alt, dist_alt, face_alt, dot_alt in candidates:
            improved = dot_alt > best_dot
            tie = np.isclose(dot_alt, best_dot)
            improved |= tie & (dist_alt < best_dist)

            best_uv = np.where(improved[:, None], uv_alt, best_uv)
            best_face = np.where(improved, face_alt, best_face)
            best_dist = np.where(improved, dist_alt, best_dist)
            best_dot = np.where(improved, dot_alt, best_dot)

        uv_coords[needs_retry] = best_uv
        face_ids[needs_retry] = best_face
        distances[needs_retry] = best_dist

    invalid = (face_ids < 0) | ~np.isfinite(uv_coords).all(axis=1)
    uv_coords[invalid] = np.nan

    return uv_coords, distances, face_ids


def _compute_vertex_adjacency(mesh: trimesh.Trimesh) -> Tuple[np.ndarray, np.ndarray]:
    adjacency = mesh.vertex_adjacency_graph
    
    # Handle both scipy.sparse and NetworkX graph formats
    if hasattr(adjacency, 'indptr'):
        # scipy.sparse format
        indptr = adjacency.indptr
        neighbours = adjacency.indices
    else:
        # NetworkX format - convert to sparse format
        import scipy.sparse as sp
        n_vertices = len(mesh.vertices)
        rows, cols = [], []
        for vertex_idx in range(n_vertices):
            if vertex_idx in adjacency:
                for neighbor in adjacency[vertex_idx]:
                    rows.append(vertex_idx)
                    cols.append(neighbor)
        sparse_matrix = sp.coo_matrix(([1] * len(rows), (rows, cols)), shape=(n_vertices, n_vertices))
        sparse_matrix = sparse_matrix.tocsr()
        indptr = sparse_matrix.indptr
        neighbours = sparse_matrix.indices
    
    return indptr, neighbours


def _laplacian_relax(mesh: trimesh.Trimesh, uv: np.ndarray, mask: np.ndarray, iterations: int) -> None:
    if not iterations or not mask.any():
        return

    indptr, neighbours = _compute_vertex_adjacency(mesh)
    for _ in range(iterations):
        updated = uv.copy()
        for idx in np.nonzero(mask)[0]:
            start, end = indptr[idx], indptr[idx + 1]
            nn = neighbours[start:end]
            if len(nn) == 0:
                continue
            updated[idx] = uv[nn].mean(axis=0)
        uv[mask] = updated[mask]


def cylindrical_uv(
    vertices: np.ndarray,
    padding: float = 0.0,
    axis: int = 2,
    centroid: Optional[np.ndarray] = None,
) -> np.ndarray:
    if centroid is None:
        centroid = vertices.mean(axis=0)
    rel = vertices - centroid

    # Choose axes for cylindrical projection (perpendicular plane)
    axes = [0, 1, 2]
    axes.pop(axis)
    x_idx, y_idx = axes

    theta = np.arctan2(rel[:, y_idx], rel[:, x_idx])
    theta = (theta + 2 * np.pi) % (2 * np.pi)
    u = theta / (2 * np.pi)

    z = rel[:, axis]
    z_min = z.min()
    z_range = z.max() - z_min
    if z_range < _EPS:
        v = np.zeros_like(u)
    else:
        v = (z - z_min) / z_range

    if padding > 0:
        scale = max(1.0 - 2.0 * padding, _EPS)
        u = u * scale + padding
        v = v * scale + padding

    uv = np.column_stack((u, v))
    return uv


def transfer_uvs(
    template_mesh: trimesh.Trimesh,
    patient_mesh: trimesh.Trimesh,
    settings: Optional[UVTransferSettings] = None,
    logger: Optional[logging.Logger] = None,
    return_debug: bool = False,
) -> np.ndarray | Tuple[np.ndarray, dict]:
    """Transfer UV coordinates from template to patient mesh.

    Args:
        template_mesh: Canonical mesh with high-quality UVs (UV0 expected).
        patient_mesh: Mesh without UVs.
        settings: Optional custom settings.
        logger: Optional logger for status output.

    Returns:
        UV coordinates for `patient_mesh` ordered per vertex. When
        `return_debug=True`, a tuple of (uv_coords, debug_dict) is returned and
        the debug dictionary contains the fallback mask and projection stats.
    """

    if template_mesh.visual.uv is None:
        raise ValueError("Template mesh does not provide UV coordinates")

    if patient_mesh.vertices.shape[0] == 0:
        raise ValueError("Patient mesh has no vertices")

    if logger is None:
        logger = _LOGGER

    settings = settings or UVTransferSettings()

    alignment = _compute_alignment(template_mesh, patient_mesh, settings)
    logger.info(
        "UV transfer alignment: scale=%.5f, rotation_det=%.5f",
        alignment.scale,
        np.linalg.det(alignment.rotation),
    )

    aligned_vertices = _apply_alignment(patient_mesh.vertices, alignment)
    aligned_normals = _rotate_normals(patient_mesh.vertex_normals, alignment)

    uv_coords, distances, face_ids = _project_onto_template(
        template_mesh,
        aligned_vertices,
        aligned_normals,
        settings,
        logger,
    )

    invalid = np.isnan(uv_coords[:, 0]) | (distances > settings.max_projection_error)
    fallback_mask = invalid.copy()

    fallback_count = int(fallback_mask.sum())
    if fallback_count:
        logger.warning(
            "UV transfer fallback triggered for %d of %d vertices (%.2f%%)",
            fallback_count,
            len(uv_coords),
            100.0 * fallback_count / len(uv_coords),
        )
        fallback_uv = cylindrical_uv(aligned_vertices, padding=settings.fallback_padding)
        uv_coords[fallback_mask] = fallback_uv[fallback_mask]
        _laplacian_relax(patient_mesh, uv_coords, fallback_mask, settings.relax_fallback_iterations)

    uv_min = np.nanmin(uv_coords, axis=0)
    uv_max = np.nanmax(uv_coords, axis=0)
    logger.info(
        "UV transfer stats: distance mean=%.4f max=%.4f, uv_range_u=[%.4f, %.4f], uv_range_v=[%.4f, %.4f]",
        float(np.mean(distances)),
        float(np.max(distances)),
        uv_min[0],
        uv_max[0],
        uv_min[1],
        uv_max[1],
    )

    if settings.clamp_epsilon > 0:
        uv_coords = np.clip(uv_coords, -settings.clamp_epsilon, 1.0 + settings.clamp_epsilon)

    if np.any(~np.isfinite(uv_coords)):
        raise ValueError("UV transfer failed: non-finite coordinates produced")

    if return_debug:
        debug_info = {
            "fallback_mask": fallback_mask,
            "distances": distances,
            "face_ids": face_ids,
        }
        return uv_coords, debug_info

    return uv_coords


def ensure_texture_visual(mesh: trimesh.Trimesh, uv_coords: np.ndarray) -> trimesh.Trimesh:
    """Attach UV coordinates to a mesh, ensuring TextureVisuals is active."""

    # Create a copy to avoid mutating input unexpectedly
    new_mesh = mesh.copy()
    if not isinstance(new_mesh.visual, trimesh.visual.texture.TextureVisuals):
        new_mesh.visual = new_mesh.visual.to_texture()
    new_mesh.visual.uv = uv_coords
    return new_mesh


def load_template(path: Path) -> trimesh.Trimesh:
    """Load template ensuring UV array is present."""
    if not path.exists():
        raise FileNotFoundError(f"Template mesh not found: {path}")
    mesh = trimesh.load(str(path), force="mesh")
    if mesh.visual.uv is None:
        raise ValueError(f"Template mesh at {path} lacks UV coordinates")
    return mesh


def log_settings(settings: UVTransferSettings, logger: Optional[logging.Logger] = None) -> None:
    logger = logger or _LOGGER
    logger.info("UV transfer settings: %s", dataclasses.asdict(settings))
