# Onboarding Tutorial Setup

This guide explains how to enable the first-time onboarding walkthrough that now ships with the project. The tutorial detects whether the application is running on a desktop display or in VR and shows the appropriate set of steps.

## Scene Setup

1. Open your scene (for example `SampleScene` or `VRTesting`) in the Unity Editor.
2. Locate the object that hosts `InputAndPlayerSwitcher` (typically under the systems or managers root). Add the new `OnboardingTutorialManager` component to the same GameObject so it can reuse the existing player references.
3. In the inspector you can:
   - Leave `Player Switcher` blank to let the script auto-discover; otherwise drag the reference explicitly.
   - Optionally enable `Show On Every Launch` while testing so the tutorial appears on each play.
   - Adjust the visual settings (panel size, colors, world-space distance) to match your scene.
4. Ensure the scene’s UI hierarchy contains an `EventSystem`. Without it the onboarding UI cannot receive input; the manager will log a warning if it does not find one at runtime.
5. Press play. On first launch the tutorial fades in once the player mode (PC or VR) has been resolved. Click or use the controllers to step through the cards.

## Customising The Content

- Default data lives in `Assets/Resources/Onboarding/PCDefaultOnboarding.asset` and `VRDefaultOnboarding.asset`. Duplicate either asset to create variants, then assign them in the manager if you prefer not to edit the defaults.
- Each step contains a title, body copy, and an optional illustration slot. You can drag sprites into the `Illustration` field to add supporting visuals.
- If you rename or relocate the assets, update the `OnboardingTutorialManager` inspector fields (or adjust the `Resources.Load` paths inside the script) so the data can still be found at runtime.

## Replay And Testing Tips

- To replay the flow during development, toggle `Show On Every Launch` in the inspector or call `ResetProgressFlag()` from an editor script, debug button, or the inspector’s context menu.
- When the overlay is open in PC mode, the cursor is automatically released so you can interact with the UI. Closing the tutorial restores the previous lock state.
- In VR, the canvas is parented to the active HMD camera and scaled by `vrCanvasScale`. Adjust this value if you prefer the cards to appear larger or farther away.

## Hook Points For Additional Systems

- `InputAndPlayerSwitcher` now exposes a `PlayerModeChanged` event and `CurrentMode` property. Subscribe to the event if you need to trigger other mode-specific systems in tandem with the tutorial.
- The tutorial sets the player preference key defined by `playerPrefsKey` (default: `OnboardingCompleted`) once the user finishes or skips the walkthrough. Delete that key to force the experience again in production builds if required.
