# VR UI Integration Notes

These steps keep the toast notifications and organ hover tooltip visible in both desktop and VR modes.

## Toast Notifications
- The `ToastNotificationCanvas` prefab already references `ToastNotificationController`. Drag it into your UI hierarchy (e.g., under `UI_Stuff`) if it is not in the scene.
- No additional setup is required beyond wiring the existing serialized fields. The controller discovers `InputAndPlayerSwitcher` automatically and re-parents the canvas under the active camera when VR mode is enabled.  
- Optional: tweak the `VR Canvas Distance`, `VR Canvas Offset`, or `VR Canvas Scale` fields in the component to control where the panel sits relative to the headset. These values are applied whenever XR is detected.

## Organ Hover Tooltip
- Select the GameObject that hosts `OrganHoverTooltip` (inside the UI tooltip canvas).
- Assign the new fields:
  - **Player Switcher**: drag the scene object that owns `InputAndPlayerSwitcher` (for example `PlayerModeManager`).
  - **VR Ray Origin** (optional but recommended): drag the right-hand controller or the XR ray interactor transform. If left blank the script searches for the first `XRRayInteractor` at runtime.
  - Adjust **VR Canvas Local Position / Scale / Euler Offset** if you need the label to sit differently in the headset view.
- During play:
  - PC mode still uses the mouse/crosshair ray and screen-space tooltip.
  - VR mode switches to the controller ray (or headset forward fallback) and moves the tooltip canvas to world-space so it hovers in front of the user.

After configuring these fields enter Play mode in both PC and VR builds to ensure the canvas positions and ray origin work with your rig. Tweaks may be necessary if your XR controllers use custom naming or offsets.
