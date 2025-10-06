"""Backend API package exposing key pipeline components."""

from types import ModuleType
from typing import Any

__all__ = ["MedicalImagingPipeline"]


def __getattr__(name: str) -> Any:
    if name == "MedicalImagingPipeline":
        from .pipeline import MedicalImagingPipeline  # Lazy import to avoid heavy deps on module import
        return MedicalImagingPipeline
    raise AttributeError(name)
