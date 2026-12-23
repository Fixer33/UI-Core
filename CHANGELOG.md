## [1.3.2] - 2026-12-23

### Fixed
- `UIManager.ShowViewAsync`: asking for a view while a view on a higher layer was still hiding (a popup fading out after its own button) returned early and left `CanBeShown` false for good, so every later show waited endlessly. The hiding view is now skipped. Hotfix on the 1.3 line (branch `hotfix/1.3`); 2.x already has this fix.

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