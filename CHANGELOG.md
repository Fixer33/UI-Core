## [1.8.0] - 2026-11-28

### Changed
- No longer depends on `com.fixer33.platform-services`; requires core 3.1.0 only. Premium buttons and selectable elements read `Core.Services.Monetization.PremiumStatus`; ad requests use core's `AutomaticAdRequest`. With platform-services installed, behaviour is the same as before; without it, premium items stay in their locked state and ad requests do nothing (as when IAP was not initialized).
- `RestoreBtn` moved to `com.fixer33.platform-services` (same GUID and namespace).
- The "Additional Canvas Views" sample (Paywall, SubscriptionButton) needs `com.fixer33.platform-services`.

## [1.7.0] - 2026-11-28

### Changed
- Requires `com.fixer33.core` 3.0.0 and the new `com.fixer33.platform-services` 1.0.0: premium buttons, ad requests on view show and `RestoreBtn` use the purchasing and ads services that moved out of core. Behaviour is unchanged.

## [1.6.1] - 2026-11-20

### Added
- Package documentation (`Documentation/Package Description.md`, `Usage Guide.md`, `Open Questions.md`) and a link to it in the README.
- `Hyperlink` and `RestoreBtn` utility elements.
- `Editor/Styles/ModuleList.uss` stylesheet for the visual module list.

### Changed
- Restyled the `CustomButton` and `SelectableElement` inspectors and the visual module list.

### Fixed
- `UIToolkitView` initialisation when placed under `UIManager`.
- View extension lookup in `UICanvasView` and `UIToolkitView` now uses `IViewExtension<IView>`.

## [1.6.0]

### Added
- Modular visual system for `SelectableElement` and `CustomButton` using `[SerializeReference]`.
- Unified UIToolkit-based custom editor for managing visual modules (Add, Remove, Reorder, Collapse).
- New `ScaleSelectionVisualModule` and `ScaleVC` for scale-based transitions.
- Automatic validation and warnings for modules with missing references in the inspector.

### Changed
- Converted all SVMs (Selection Visual Modules) and VCs (Visual Components) from `MonoBehaviour` to serializable classes.
- `CustomButton` inspector now hides standard Unity Button transition fields to focus on modular visuals.
- Improved runtime stability by gracefully handling destroyed target objects in visual modules.

### Fixed
- Inspector focus loss when editing module field values.
- Multi-click requirement for module management buttons.

## [1.5.0]

### Added
- Parameter overrides

## [1.4.0]

### Added
- Standalone animation system for visual components (DOTween independent).
- `SelectableElement` now supports hover detection and animated visual modules.
- New `StandaloneAnimatedVC` and `StandaloneAnimatedSVM` base classes for custom animations.
- Configurable timescale dependence for animations.
- UIToolkit-based custom editors for visual components and selection modules for improved UX.
- Custom buttons
- Premium states for CustomButton and SelectableElement
- Scriptable property overrides for all visual components and selection modules.

## [1.3.0] - 2026-05-04

### Added
- `ViewShowButtonAttribute`: Allows declarative view navigation by marking `Button` fields in `UICanvasView`.

## [1.2.0] - 2026-03-24

### Added
- View Extensions system: `IViewExtension` and `ViewExtensionBase` to extend view lifecycle.
- New `UIViewCollectionOverride` types for platform and screen ratio based view selection.

### Changed
- `SelectableElement`: Initialization moved to on-demand to avoid unnecessary setup.
- `UICanvasView`: Canvas component is now toggled alongside GameObject for accurate visibility detection.

## [1.1.0] - 2025-10-06

### Added
- Selectable element logic

### Changed
- Loading screen sample updated

## [1.0.0] - 2025-03-10

### Fixed
- Samples script folder for canvas scripts

## [1.0.2] - 2025-03-07

### Changed
- Removed custom localized button and label because Unity already has binding for Localization package

## [1.0.1] - 2025-03-02

### Changed
- Added dependency for core package

## [1.0.0] - 2025-02-24

### Added
- Created first version of package