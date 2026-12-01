## [2.0.2] - 2026-12-01

### Fixed
- `ViewVariantPlatformFilter` never left anything out of a player build: it ran as an `IPreprocessBuildWithReport` step, after Addressables had already built the content in its `BuildPlayerProcessor.PrepareForBuild`. It is now a `BuildPlayerProcessor` (order -20, before Addressables' 1), so variants for other platforms really stay out of the content build. The menu item *Build Addressables for active platform (filtered)* was not affected.
- A `Preload` view with no variant for the current platform no longer breaks preloading: it is skipped (logged once per preload), the other views of the scope still load, and `Show` of it fails as before. Together with `ViewVariantPlatformFilter` this lets a view exist only on some platforms (e.g. store popups left out of a YouTube build).

## [2.0.1] - 2026-12-01

### Fixed
- A layout change that picks another variant no longer leaves hidden `Preload` views missing: the hidden instance is destroyed and a new hidden instance of the new variant is created right away. Views that register themselves when created (a paywall the ad service shows) or show themselves (a no-internet popup) keep working after a rotation or resize. `Lazy` views are unchanged: they are created on their next `Show`.

## [2.0.0] - 2026-11-30

Views for game states (Game States design, §5). Requires `com.fixer33.core` 4.0.0 and `com.unity.addressables` 2.8.1. The legacy `UIManager`, `UIInstaller`, `UILayer` enum and `UIViewCollectionOverrideBase` work as before (now on top of the view service, all `[Obsolete]`); see `Documentation/Migration 1.x to 2.0.md`.

### Added
- `IViewService` / `ViewService`: shows only the views the active game state needs. `Show<T>` loads the prefab through the owning scope's `ContentScope`, instantiates it with `InstantiateAsync`, injects it from the owning container, binds its data (`IBindableView`) and shows it; also `Hide`, `Back` (back-stack per layer), `TryGet`, `Warm`, `IsRegistered`, `GetCurrent`, `VisibilityChanged`. Lookups go state first, then global. Requests on one layer run in order without polling; other layers don't wait. The service implements core's `IStateTransitionPresenter` (transition view with progress through `ITransitionProgressView`, entry view).
- `GlobalViewsModule` (config module: layers asset, global views, EventSystem prefab; binds the service) and `StateViewsModule` (state module: preloads during the transition, hides on exit, destroys and releases after the state's controllers).
- `ViewEntry` (type, instance id or "any id" with a pool, layer, `ViewLoadPolicy` Preload/Lazy, `ViewKeepPolicy` KeepWhileState/DestroyOnHide, variants), `ViewVariant` (platforms, `LayoutCondition`, `AssetReferenceGameObject`), `ViewVariantSelector` (first match wins, last is the default).
- UI layers: Project Settings → Fixer33 → UI Layers (reorderable list, Default and Popup always present but movable, band size, "hides layers above"), stored in `Assets/Settings/Fixer33/UI Layers.asset` (`UILayerSettings`). `ViewLayer` struct (stable id + name) with a dropdown drawer, `ViewLayer.Default` / `ViewLayer.Popup`, `ViewLayer.FromLegacy(UILayer)`. Sorting order = position × band size.
- `IMultipleViewInstance.SetMultipleViewId(int)` (default method) so the service can give pooled instances their id.
- `IViewInstantiator` seam; EditMode tests for the view service.
- Rebuild on layout change (Game States design, §6): when `IScreenLayoutService.LayoutChanged` selects another variant for an instantiated view, a visible view is rebuilt in place (state captured, new variant loaded, instantiated hidden, injected, re-bound with the data it was last shown with, state restored, then swapped instantly in one frame; the old prefab load is released), a hidden view is destroyed and released, and pooled instances of the old variant are dropped. Rebuilds run in the layer's queue; changes during a rebuild are coalesced; leaving a state cancels its rebuilds. Works with Game view resizes in Play Mode.
- `IViewService.ViewRebuilt(IView old, IView new)` event, `ViewService.IsRebuilding`, `UICanvasView.IsShowingAfterRebuild` (the automatic ad request on show start skips the rebuild's show).
- Variant platform filter (Editor): for a player build, view variants whose `Platforms` don't include the target platform (mapped from the build target, `SAMSUNG_BUILD` for Android) are left out of the Addressables content build; layout-only variants stay. The prefabs' entries are taken out of their groups for the build and restored afterwards (backup in `Library/Fixer33`, also restored after a failed build or on editor load). A prefab a kept variant also uses stays. Menu *Tools > Fixer33 > Content > Check view variants for active platform* (dry run) and *Build Addressables for active platform (filtered)*.
- **Legacy support (Game States design, section 11).** `UIInstaller` creates one global "Legacy" scope in the view service: its prefabs (plus the first usable override, same selection as before: `UIInstaller.SelectViewPrefabs`) as `ViewEntry` objects with direct prefab references, `Preload` + `KeepWhileState`, layer Default; they are instantiated synchronously when the container resolves and the start view is shown instantly. It joins the service of a `GlobalViewsModule` when the project has a game states config (install the UI Installer after the Game States Installer) and binds its own service when it has none (optional *Layers* field on the installer).
- `UIManager` is a facade over `IViewService` with the same public API (`Instance`, `ShowViewAsync` overloads, `ShowViewAsPopupAsync`, `GetView`, `RegisterView` / `UnRegisterView`, `ViewVisibilityChanged`, `PreviousMainView`, `CanBeShown`, `WaitUntilCanBeShown`, `ExecuteWhenCanBeShown`, `Create`), the same layer hiding rules and the same callback order (`activeViewHidden`, `newViewShown`, `onError`). Views placed in scenes that register themselves keep working (external views of the Legacy scope: never destroyed, own sorting order). `UIManager.Create` without Zenject makes a standalone service.
- `ViewService.AttachLegacy`, `RegisterExternal` / `UnregisterExternal`, `EnsureLegacyLayers`, `Legacy` (the legacy `ViewRegistry`); `ShowOptions.Layer` / `OnLayer` (show a view on another layer than its entry's); `ViewVariant.FromPrefab` / `DirectPrefab` / `ContentKey` and `DirectContentBackend` (direct references, no Addressables); `SynchronousViewInstantiator`; `UILayerSettings.HasLegacyLayers`, `CreateWithLegacyLayers`, `CreateLegacy`: Custom1..4 are added automatically (to a runtime copy; the asset is not changed) in the old order Main, Custom1, Custom2, Popups, Custom3, Custom4.
- `Documentation/Migration 1.x to 2.0.md`: steps, behaviour differences, mapping from the old API to the new, override assets to variants.
- EditMode tests for the legacy path (start view, callback order for each hide/show combination, popups, custom layers, unknown views, scene views, override selection).

### Deprecated
- `UIManager`, `UIInstaller`, the `UILayer` enum, `UIViewCollectionOverrideBase` and its subclasses (`PlatformViewCollectionOverride`, `ScreenRatioViewCollectionOverride`, `PlatformScreenRatioViewCollectionOverride`) are `[Obsolete]` with a message that points to the replacement. They compile with warnings only. `IMultipleViewInstance` is not obsolete: the view service uses it.

### Changed
- Legacy views keep the Canvas sorting order of their prefab (layers sort only the views of entries made for the view service).
- `UICanvasView` and `UIToolkitView` register with the legacy `UIManager` unless they were made by the view service (they no longer skip registration just because the service was injected, so scene views keep working next to the service). `BackToPreviousView()` tries the service's back-stack first and falls back to `UIManager.PreviousMainView`; `[ViewShowButton]` targets of the Legacy scope go through `UIManager`.
- `UIManager` no longer derives from `SingletonBehaviour<UIManager>` (it has its own `Instance`).
- **`UICanvasView` hides by disabling its canvases and graphic raycasters (`SetVisible`), never by deactivating the GameObject.** `SetActive(bool)` now does the same as `SetVisible`. Hidden views stay active, so their `Update` keeps running.
- `UICanvasView` implements `ICapturableViewState` through `CaptureState` / `RestoreState`, gets the view service injected (`ViewService` property) and, when created by the service, doesn't register with `UIManager`. It only unregisters from `UIManager` when it registered.
- `[ViewShowButton]`: reflection is cached per view type (base classes included), `Button` subclasses are accepted, and the click goes through `IViewService` when the service knows the target (else `UIManager`). `BackToPreviousView` uses the service's back-stack of the view's layer.
- `UICanvasView.OnValidate` (Editor) adds a missing `CanvasScaler` / `GraphicRaycaster` on the root canvas and a `GraphicRaycaster` on nested canvases with selectables, with a warning. Subclasses that declare their own `OnValidate` get a CS0114 warning: make it `protected override` and call `base.OnValidate()`.
- Samples: view bases use `SetVisible`; `LoadingScreen` shows real transition progress and skips `Update` while hidden; `Paywall.OnValidate` overrides the base.
- Variant platform filter: a WebGL build with `YOUTUBE_BUILD` maps to `YouTube` (core 4.0.0's `BuildPlatformMapping`), so it keeps `YouTubeMobile` and `YouTubeDesktop` variants (the form factor is picked at startup) and leaves out web-only ones.

### Fixed
- `UIManager.ShowViewAsync` no longer stops when a higher layer's view is alive but invisible (a popup that closed itself and is still playing its hide animation): it used to return without showing the new view and leave `CanBeShown` false, so every later `ShowViewAsync` waited forever. The view is skipped and leaves its layer when its hide finishes. Ported from HellTower's local 1.5.0 (reverses the 1.x "intended" note).
- `UIManager.WaitUntilCanBeShown` on WebGL waits in unscaled time: with `Time.timeScale = 0` (paused game) UniTask's default delay never finished, so a view requested while another was still switching was never shown. From HellTower.
- EditMode tests for both the self-hiding popup case and the YouTube variant filter.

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