# UI Core (`com.fixer33.ui-core`) — Package Description

> Version described: **2.0.0** (`package.json`). Unity **6000.0** or newer.
> Written from the package contents only (code, asmdefs, `package.json`, README, CHANGELOG, samples).
> Anything inferred rather than read directly is marked **(assumed)**. Unclear points are listed in [Open Questions.md](Open%20Questions.md).

## 1. Purpose and audience

UI Core is the shared UI foundation of the author's (GitHub `Fixer33`) family of `com.fixer33.*` Unity packages. It gives a game project:

- a **view service** (`IViewService` / `ViewService`, 2.0.0) that shows only the views the current game state needs, loads them through Addressables, picks a prefab variant per platform and screen layout, orders them on project-defined UI layers and releases them when the state ends;
- the legacy **view manager** (`UIManager`) that registers screens/popups ("views"), switches between them on layers and tracks the previous main view;
- **view base classes** for uGUI Canvas (`UICanvasView`, `UICanvasView<T>`) and UI Toolkit (`UIToolkitView`);
- a legacy **Zenject installer** (`UIInstaller`) that builds the whole UI hierarchy at startup;
- **view extensions**, **declarative navigation buttons** and **view collection overrides** (per platform / screen ratio prefab sets);
- a **selectable element** system and a **custom button** whose visuals are configured through serializable modules, including a "premium" (locked behind a purchase) state;
- a small utility component (`Hyperlink`). `RestoreBtn` moved to `com.fixer33.platform-services` in 1.8.0.

Audience: Unity developers building mobile/PC/WebGL games with Zenject, UniTask, Addressables and the `com.fixer33.core` game states and service layer. The package assumes that stack; it is not a standalone UI library.

## 2. Architecture and main components

Root namespace is `UI` (asmdef `rootNamespace`). Runtime assembly `com.fixer33.ui-core`, editor assembly `com.fixer33.ui-core.Editor`.

```
Runtime/
  Views/                            UI: the view service (2.0.0)
    Service/                        IViewService, ViewService, ShowOptions, ViewRegistry, ViewServiceSettings,
                                    ViewInstanceInfo, IViewInstantiator, AsyncViewInstantiator,
                                    ITransitionProgressView, StateTransitionViewData
    Entries/                        ViewEntry, ViewLoadPolicy, ViewKeepPolicy, ViewVariant, LayoutCondition,
                                    ViewVariantSelector
    Layers/                         ViewLayer, UILayerSettings, UILayerDefinition
    Modules/                        GlobalViewsModule, StateViewsModule
  UIManager.cs                      UI.UIManager, UILayer, VisibilityChangeType
  UIInstaller.cs                    UI.UIInstaller (Zenject ScriptableObjectInstaller)
  UIViewCollectionOverrideBase.cs   UI.UIViewCollectionOverrideBase
  IMultipleScreenInstance.cs        UI.IMultipleViewInstance   (file name differs from type name)
  ViewBases/                        UI.ViewBases: UICanvasView, UICanvasView<T>, UICanvasViewParameters,
                                    UICanvasViewUnityEvents, ViewShowButtonAttribute,
                                    UIToolkitView, ElementQuery, ForPlatforms
  ViewExtensions/                   UI.ViewExtensions: IViewExtension, IViewExtension<TView>,
                                    ViewExtensionBase, ViewExtensionBase<TView>
  ViewCollectionOverrides/          UI.ViewCollectionOverrides: PlatformViewCollectionOverride,
                                    ScreenRatioViewCollectionOverride, PlatformScreenRatioViewCollectionOverride
  ElementSelection/                 UI.ElementSelection: SelectableElement, SelectableElementGroup,
                                    SelectableElementModule, ISelectableElementVisualModule,
                                    SelectionVisualState, SelectableElementUnityEvents
    VisualModules/                  UI.ElementSelection.VisualModules: *SelectionVisualModule, SelectionModuleState<T>
  CustomButtons/                    UI.CustomButtons: CustomButton, CustomButtonModule, *VC classes,
                                    ICustomButtonVisualComponent, ICustomButtonAnimatedVisualComponent,
                                    CustomButtonVisualState, CustomButtonState<T>
  UtilityElements/                  UI.UtilityElements: Hyperlink
Editor/                             UI.Editor: inspectors and property drawers (UI Toolkit); Views/: UI Layers
                                    Project Settings page, ViewLayer drawer
Tests/                              EditMode tests of the view service (+ a test-only runtime assembly of test views)
Samples~/                           Two importable samples (see section 6)
```

### 2.1 View service (2.0.0)

Replaces `UIManager` for projects on core 4.0.0's game states (Game States design, §5). Namespace `UI`, folder `Runtime/Views`.

| Type | Role |
|---|---|
| `IViewService` / `ViewService` | `Show<T>(data, ShowOptions, ct)` → `UniTask<T>`, `Show(Type, ...)`, `Hide<T>(instant, id)`, `Hide(IView)`, `Back(ViewLayer)` → `UniTask<bool>`, `TryGet<T>`, `Warm<T>`, `IsRegistered`, `GetCurrent(layer)`, `TryGetLayer(view)`, events `VisibilityChanged(IView, bool)` and `ViewRebuilt(IView old, IView new)` (layout change). `ViewService` is a plain class bound in the global container; it also implements core's `IStateTransitionPresenter`, `IInitializable` (preloads global `Preload` views) and `IDisposable`. Extra public members for modules and later tasks: `Global`, `AttachState`, `GetRegistry`, `PreloadAsync`, `HideAllAsync`, `DetachState`, `GetInstances`, `CurrentLayout`, `IsRebuilding`, `Layers`, `Root`. It rebuilds views whose variant changes when `IScreenLayoutService.LayoutChanged` fires (Usage Guide 3.15) |
| `ShowOptions` | `InstanceId`, `Instant`, `SkipBackStack` |
| `ViewRegistry` | The entries and instances of one scope (global or one entered state); bound in that scope's container. Lookups go state first, then global |
| `ViewEntry` | Type (`TypeReference<IView>`), instance id / "any id" + pool capacity (multi-instance views), `ViewLayer`, `ViewLoadPolicy` (`Lazy` / `Preload`), `ViewKeepPolicy` (`KeepWhileState` / `DestroyOnHide`), `ViewVariant` list |
| `ViewVariant`, `LayoutCondition` | Platforms (`PlatformSpecification`), orientation (`Any` / `Portrait` / `Landscape`, square counts as both) plus an optional short side / long side ratio range, `AssetReferenceGameObject` prefab |
| `ViewVariantSelector` | `Select(variants, platform, layout)`: first match wins, last is the default; -1 without variants. Pure, so it can run again on a layout change |
| `ViewInstanceInfo` | What `GetInstances()` lists: view, entry, instance id, variant index, registry, layer, shown |
| `ViewLayer`, `UILayerSettings`, `UILayerDefinition` | UI layers (see 2.1.1) |
| `GlobalViewsModule` (`GameStatesConfigModule`) | Binds `ViewServiceSettings` (layers asset, global views, EventSystem prefab) and `ViewService` (as `IViewService`, `IStateTransitionPresenter`, ...) and the global `ViewRegistry` |
| `StateViewsModule` (`GameStateModule`) | A state's views: `InstallBindings` attaches the state's registry, `EnterAsync` preloads, `ExitAsync` hides, `Release` destroys and releases |
| `IViewInstantiator` / `AsyncViewInstantiator` | `Object.InstantiateAsync` in Play Mode, `Instantiate` outside it; tests bind a synchronous one |
| `ITransitionProgressView` | Transition view that receives `SetProgress(0..1)` |
| `StateTransitionViewData` | Data the transition view is shown with |

Behaviour:

- **Instances.** Prefabs load through the owning scope's `ContentScope` (Addressables). The instance is created with `InstantiateAsync` under an inactive staging object, injected from the owning container (so `[Inject]` runs before `Awake`), moved under the plain `UI` root (no Canvas) into a group per scope, and hidden. One in-flight creation per view is shared by every caller.
- **Queue per layer.** Show / hide / back requests on one layer run in call order, each awaiting the previous one (no polling); other layers don't wait. A request cancelled while waiting is dropped without letting the next one start early.
- **Layers.** One current view per layer; replacing it pushes the old one (with its last data) onto the layer's back-stack. A layer with "hides layers above" hides the current views of higher layers (through their queues), except the transition view. A view that hides itself leaves its layer.
- **Binding.** Data passed to `Show` is bound through core's `IBindableView` before the view is shown, and passed to `IView.Show` as before.
- **Memory.** `Preload` entries are instantiated hidden during the state's transition (global ones when the service initializes). `DestroyOnHide` destroys and releases on hide; instances of "any id" multi-instance entries go to a pool instead. Leaving a state destroys every instance of its registry, drops them from layers and back-stacks and releases their prefabs; the state's `ContentScope` is disposed by the machine right after.
- **Transitions.** Transition views are looked up in the global registry only, shown with `StateTransitionViewData`, get progress through `ITransitionProgressView`, and are protected from "hides layers above". The entry view is looked up state first.

#### 2.1.1 UI layers

- **Project Settings → Fixer33 → UI Layers** edits `UILayerSettings` (asset at `Assets/Settings/Fixer33/UI Layers.asset`, created on first open): a drag-reorderable list, a band size (100 by default) and "hides layers above" per layer. Default and Popup always exist and can't be removed; every layer can be moved anywhere.
- Sorting order = list position × band size + the prefab canvas's own sorting order (clamped to the band). Changing the list re-sorts live views.
- `ViewLayer` (stable id + stored name) with a dropdown drawer; `ViewLayer.Default`, `ViewLayer.Popup`, `default(ViewLayer)` = Default, `ViewLayer.FromLegacy(UILayer)`.
- Named `ViewLayer` rather than `UILayer` because the legacy `UILayer` enum stays in the same `UI` namespace as `IView` until the legacy API is removed.
- Independent of Unity's GameObject layers and Sorting Layers.

### 2.2 Legacy view model (`UIManager`, `UIInstaller`)

> As of 2.0.0 these are `[Obsolete]` and run on the view service: `UIInstaller` creates the global Legacy scope (direct prefab references, `Preload` + `KeepWhileState`), `UIManager` is a facade with the same API and rules, and it is no longer a `SingletonBehaviour`. The text below describes the 1.x behaviour that is kept; see `Migration 1.x to 2.0.md` for what changed.

Unchanged in 2.0.0 and still working; later versions turn it into forwarders to the view service.

The view contract `IView` (plus `IViewData` and `ViewVisibilityArgs`) is defined in `com.fixer33.core`, not in this package. UI Core provides implementations and the manager.

**`UIManager`** (`SingletonBehaviour<UIManager>` from core, `DontDestroyOnLoad`):
- `static UIManager Create(Type startViewType, params GameObject[] viewPrefabs)` creates a `"UI"` GameObject, adds the manager and instantiates every view prefab as a child.
- In `Start()` every child `IView` is registered; the start view is shown instantly, all others hidden instantly, and the start view becomes the active `Main` layer view.
- Views can also live outside the manager hierarchy: `UICanvasView`/`UIToolkitView` register themselves in `Awake` when they are not children of the manager (`RegisterView` / `UnRegisterView`).
- **Single vs multiple instances.** A view type is registered once, unless it implements `IMultipleViewInstance` (`int GetMultipleViewId()`), in which case several instances are keyed by that id and must be addressed with `multipleViewInstanceId`.
- **Layers.** `UILayer` = `Main(0)`, `Custom1(1)`, `Custom2(2)`, `Popups(3)`, `Custom3(4)`, `Custom4(5)`. One active view per layer. Showing a view on a layer hides any visible view on higher layers, then hides the current view of that layer and shows the new one. If a higher layer still holds a view that is alive but not visible (a popup still playing its hide animation), 2.0.0 skips it and goes on; 1.x stopped there and left `CanBeShown` false forever. That early return had been confirmed as intended, then HellTower hit it as a deadlock and fixed it locally; 2.0.0 takes that fix.
- **Transitions.** `VisibilityChangeType` = `Regular` (animated `Show`/`Hide`) or `Instant` (`ShowInstant`/`HideInstant`), chosen separately for the outgoing and incoming view.
- **Serialization of transitions.** A `_canBeShown` flag blocks overlapping switches; `WaitUntilCanBeShown()` polls every 100 ms; `ExecuteWhenCanBeShown(Action)`. On `UNITY_WEBGL` these return UniTask, elsewhere `System.Threading.Tasks.Task` (alias `UnifiedTask`).
- **Back navigation.** `PreviousMainView` stores the last view replaced on the `Main` layer (single slot, not a stack). The author confirmed a stack is planned for a future version, not the current one.
- **Event.** `ViewVisibilityChanged` re-raises every registered view's `VisibilityChanged`.
- Editor-only context menu on the component: **Print all registered views**.

**`UIInstaller`** (`ScriptableObjectInstaller`, asset menu **Create > Installers > UI**). Fields: EventSystem prefab, start view type (`TypeReference<IView>`), base view prefabs, `UIViewCollectionOverrideBase[]`, and a `PlatformDependentReference<StyleSheet>`. `InstallBindings()`:
1. binds the platform style sheet as `StyleSheet` (consumed by `UIToolkitView` through `[Inject]`);
2. picks the first override whose `CanBeUsed()` is true and builds the prefab array from it, else uses the base prefabs;
3. calls `UIManager.Create(...)`, instantiates the EventSystem under it and runs `Container.InjectGameObject` on the hierarchy.
`OnValidate` clears base prefab entries that have no `IView` component.

**View collection overrides.** `UIViewCollectionOverrideBase` (ScriptableObject) holds replacement prefabs; `CreateViewPrefabArray(basePrefabs)` swaps each base prefab for an override of the same view type (and same multiple-view id, if applicable). `CanBeUsed()` is abstract. Concrete assets (menu **Create > UI > View collection overrides > ...**):
- `PlatformViewCollectionOverride` (**Platform**): `PlatformSpecification` match.
- `ScreenRatioViewCollectionOverride` (**Screen ratio**): `Screen.width / Screen.height` in `[min, max]`.
- `PlatformScreenRatioViewCollectionOverride` (**Platform and screen ratio**): both.

### 2.3 Canvas views (`UI.ViewBases.UICanvasView`)

Abstract `MonoBehaviour, IView, ICapturableViewState`, `[RequireComponent(typeof(Canvas))]`, `[DefaultExecutionOrder(100)]`. Each view is its own root Canvas with its own `CanvasScaler` and `GraphicRaycaster`.
- Public API: `Show(onComplete, onHide, data)`, `Hide(onComplete)`, `ShowInstant(data)`, `HideInstant()`, `IsVisible()` (GameObject active **and** `Canvas.enabled`), `IsInHierarchy`, `GameObject`; events `VisibilityChanged`, `ShowStart`, `Shown`, `HideStart`, `Hidden`.
- Subclass must implement `ShowVisually`, `HideVisually`, `ShowInstantVisually`, `HideInstantVisually`.
- Protected helpers: `ViewService` (injected `IViewService`, optional), `UIManager` (legacy), `Canvas`, `ViewData`, `GetViewData<T>(useCached)`, `SetVisible(bool)` (turns the view's canvases and graphic raycasters off/on, restoring nested ones that were already off, and keeps the GameObject active), `SetActive(bool)` (same as `SetVisible` since 2.0.0), `RefreshVisibilityTargets()`, `BackToPreviousView()` (view service back-stack of the view's layer, else `PreviousMainView`), `AddButtonSubscriptions(list)`, hooks `OnShowStart/OnShown/OnHideStart/OnHidden`, `CaptureState()` / `RestoreState(object)` (explicit `ICapturableViewState`).
- Data: views opt into typed data with core's `IBindableView<TData>`; the base doesn't implement `IBindableView` itself, so a subclass's typed `Bind` is the one called.
- A view created by the view service is injected before `Awake` and does not register with `UIManager`. Views registered with `UIManager` in `Awake` unregister in `OnDestroy`; others don't touch it.
- **`ViewShowButtonAttribute(Type viewType)`** on a field: the fields are found once per view type (walking base classes) and cached in a static dictionary. The field must be a `Button` or subclass, its view type must implement `IView`, and a null button logs a warning. Valid buttons call `IViewService.Show(viewType)` when the service knows the type, else `UIManager.ShowViewAsync(viewType)`.
- **`OnValidate`** (Editor, delayed): adds a missing `CanvasScaler` / `GraphicRaycaster` to the root canvas and a `GraphicRaycaster` to nested canvases that hold `Selectable`s, with a warning, in Prefab Mode and on plain scene objects; prefab instances only get the warning. Subclasses that declare `OnValidate` should override it and call the base.

**`UICanvasView<T> where T : UICanvasViewParameters`** seals `Awake/Start/OnDestroy/Show/ShowInstant` and exposes `OnAwakeEarly`, `OnAwakeLate`, `OnStart`, `OnDestroyView`. `Parameters` (serialized `T`) provides:
- `CallAdOnShowStart` (`PlatformSpecification`): an `AutomaticAdRequest` (core) is invoked on every `Show`/`ShowInstant` for those platforms;
- `EnableOnStart` (`Behaviour[]` enabled in `Awake`);
- `CallUnityEvents` + `UnityEvents` (`UICanvasViewUnityEvents`: `OnShowStart`, `OnShown`, `OnHideStart`, `OnHidden`, `OnVisibilityChanged(bool)`).

### 2.4 UI Toolkit views (`UI.ViewBases.UIToolkitView`)

Abstract `MonoBehaviour, IView`, `[RequireComponent(typeof(UIDocument))]`. Visibility is done by toggling the GameObject. Features:
- `[ElementQuery]` / `[ElementQuery("name")]` on fields: the field is filled with `Document.rootVisualElement.Q(name)` on every `OnEnable`. Without a name, `_myField` maps to `MyField`.
- `[ForPlatforms(PlatformSpecification, useVisibility = false)]` on a queried field hides the element on non-matching platforms (`display: none`, or `visible = false` when `useVisibility`).
- Injected `StyleSheet` (from `UIInstaller`) is added to the root element on enable.
- Hooks: `OnEnablePreQuery`, `OnEnableLocal`, `ApplyAnimationStyles`, `OnShowStart/OnShown/OnHideStart/OnHidden`; serialized `_animationTime` delays the "shown" callback.
- Initialisation runs for every view. Under `UIManager` only registration is skipped (fix in source; deferred with `UIToolkitView`, see Open Questions).

### 2.5 View extensions (`UI.ViewExtensions`)

`IViewExtension<out TView>` exposes `View` and internal lifecycle methods `ShowStart/Shown/HideStart/Hidden`. `ViewExtensionBase<TView>` (MonoBehaviour) implements them explicitly and forwards to abstract `OnShowStart/OnShown/OnHideStart/OnHidden`. Non-generic `IViewExtension` and `ViewExtensionBase` exist for `IView`. Both view bases collect extensions with `GetComponents<IViewExtension>()` in `Awake` and notify them around each transition. Because the lifecycle members are `internal`, only `ViewExtensionBase` types can implement the interface from outside the assembly (assumed by language rules). **Known bug (confirmed by the author, to be fixed):** `ViewExtensionBase<TView>` and `ViewExtensionBase` implement only `IViewExtension<TView>`, not the non-generic `IViewExtension`, so that lookup does not find them and their callbacks are not invoked in 1.6.0.

### 2.6 Selectable elements (`UI.ElementSelection`)

- **`SelectableElement`** (component menu **UI/Element Selection/Selectable Element**, execution order -101): pointer click/enter/exit handler with `IsSelected`, `IsHovered`, `IsPremiumState`, `Interactable`, `Selectable`, `SetSelected(bool)`, events `Clicked` and `SelectionStateChanged`, UnityEvents (`SelectableElementUnityEvents.OnSelectionChanged`, `OnPointerClick`). Settings: selected by default, unselect on click, premium. Clicks are delayed by the longest module animation duration (unscaled). `TryGetPayload<T>` / `GetPayload<T>` find a `Behaviour` on the element or its children ("payload"). Runtime overrides: `SetColorOverride`, `SetAlphaOverride`, `SetFontOverride`, `SetToggleOverride`, `SetScaleOverride` per `SelectionVisualState` (`Default`, `Selected`, `Hovered`, `Premium`), and `ClearOverrides()`. Modules are initialised on demand.
- **`SelectableElementGroup`** (menu **UI/Element Selection/Selectable Element Group**, order -100): radio-group behaviour across child elements; `ElementSelected` event, `ActiveSelectedElement`, `Elements`, `RegisterElement`, `DeRegisterElement`, `ClearSelection`, `UpdateElements`, `TryGetWithPayload<T>(out script, out element, predicate)`.
- **Modules** (`[SerializeReference] ISelectableElementVisualModule[]`): base `SelectableElementModule` (animate / duration / unscaled time; coroutine lerp run on the owner). Built-in: `GraphicsColorSelectionVisualModule`, `CanvasGroupSelectionVisualModule` (alpha + interactable/raycast/ignore-parent flags via `CanvasGroupData`), `FontSelectionVisualModule` (TMP font), `GameObjectToggleSelectionVisualModule`, `ScaleSelectionVisualModule`. Optional states use `SelectionModuleState<T>` (`Enabled`, `Value`, `GetValue(default)`).

### 2.7 Custom buttons (`UI.CustomButtons`)

- **`CustomButton : UnityEngine.UI.Button`**: replaces Unity's transition with modules (`[SerializeReference] ICustomButtonVisualComponent[]`). `DoStateTransition` dispatches `OnNormal/OnHighlighted/OnPressed/OnSelected/OnDisabled`; a premium flag switches to `OnPremium`. Left click only; `onClick` is invoked after the longest `ICustomButtonAnimatedVisualComponent.GetAnimationDuration()`. Runtime overrides `SetColorOverride/SetAlphaOverride/SetFontOverride/SetToggleOverride/SetScaleOverride(CustomButtonVisualState, enabled, value)` and `ClearOverrides()`; `CustomButtonVisualState` = `Normal`, `Highlighted`, `Pressed`, `Selected`, `Disabled`, `Premium`.
- **Modules ("VC" = visual component)**: base `CustomButtonModule`; built-in `GraphicsColorVC`, `CanvasGroupVC`, `FontVC`, `GameObjectToggleVC`, `ScaleVC`. Per-state values use `CustomButtonState<T>`.

### 2.8 Premium state (shared by `SelectableElement` and `CustomButton`)

When the `_isPremium` flag is set, the element subscribes to core's `IAP.Initialized` and `IAP.PremiumPurchased`. While `IAP.IsInitialized && IAP.IsPremiumPurchased()` is false the element is in premium (locked) state: premium visuals are applied and a click invokes `new AutomaticAdRequest(true)` (core) instead of the normal click. What that request does (for example opening a paywall) is decided in `com.fixer33.core` (assumed).

### 2.9 Utility elements (`UI.UtilityElements`)

- `Hyperlink` (requires `Button`): opens `LinkInstaller.GetLink(LinkId)` from core.
- Premium state (`CustomButton`, `SelectableElement`) reads core's `PremiumStatus`; ad requests use core's `AutomaticAdRequest` (1.8.0). Both do nothing without `com.fixer33.platform-services`.

## 3. Public API surface and extension points

| Kind | Entry point |
|---|---|
| Bootstrap | `GlobalViewsModule` on the game states config + `StateViewsModule` on states (view service); legacy: `UIInstaller` asset in a Zenject context, or `UIManager.Create(startViewType, prefabs)` |
| Navigation (view service) | `IViewService.Show<T>` / `Hide<T>` / `Back(layer)` / `TryGet<T>` / `Warm<T>` / `VisibilityChanged` |
| UI layers | Project Settings → Fixer33 → UI Layers; `ViewLayer`, `UILayerSettings` |
| Variants | `ViewEntry.Variants` (`ViewVariant`: platforms, `LayoutCondition`, prefab); `ViewVariantSelector` |
| Typed data / UI state | `IBindableView<TData>`, `ICapturableViewState` (core); `CaptureState` / `RestoreState` on canvas views |
| Transition progress | `ITransitionProgressView` |
| Instantiation seam | `IViewInstantiator` |
| Navigation | `UIManager.ShowViewAsync<T>(...)` / `ShowViewAsync(Type, ...)` (hide type, show type, callbacks, `UILayer`, `IViewData`, multiple-view id), `ShowViewAsPopupAsync<T>(...)`, `GetView<T>(id?)`, `GetView(Type, id?)`, `PreviousMainView`, `WaitUntilCanBeShown()`, `ExecuteWhenCanBeShown(Action)`, `CanBeShown`, `ViewVisibilityChanged`, `RegisterView`, `UnRegisterView` |
| New canvas view | Subclass `UICanvasView` or `UICanvasView<TParams>` with a `UICanvasViewParameters` subclass; implement the four `*Visually` methods |
| New UI Toolkit view | Subclass `UIToolkitView`; use `[ElementQuery]`, `[ForPlatforms]` |
| Declarative navigation | `[ViewShowButton(typeof(TargetView))]` on a `Button` field of a `UICanvasView` |
| Multi-instance views | Implement `IMultipleViewInstance` |
| Lifecycle add-ons | Subclass `ViewExtensionBase<TView>` / `ViewExtensionBase` |
| Prefab set variants | Subclass `UIViewCollectionOverrideBase` and implement `CanBeUsed()` |
| Selection visuals | Subclass `SelectableElementModule` (or implement `ISelectableElementVisualModule`); mark `[Serializable]` |
| Button visuals | Subclass `CustomButtonModule` (or implement `ICustomButtonVisualComponent` / `ICustomButtonAnimatedVisualComponent`); mark `[Serializable]` |
| Inspector validation | Override `IsValid(out string errorMessage)` in a module; the inspector shows an error box when it returns false |

Note: `UIManager.ShowViewAsync` is `async void` (fire-and-forget); completion is reported through the `newViewShown` / `onError` callbacks.

## 4. Dependencies

### Declared (`package.json`)
- `com.fixer33.core` **4.0.0** — Git URL `https://github.com/Fixer33/PackageCore.git`. Brings UniTask and the Extenject fork (git packages, installed through the Package Installer's dependency list).
- `com.unity.addressables` **2.8.1** (registry).

### Assembly references (`com.fixer33.ui-core.asmdef`)
- `com.fixer33.core` — `IView`, `IViewData`, `ViewVisibilityArgs`, `SingletonBehaviour<T>`, `TypeReference<T>`, `PlatformDependentReference<T>`, `PlatformSpecification`, `PlatformUtility`, `IAP`, `AutomaticAdRequest`, `LinkInstaller`, `LinkId`, `IsAlive()` helper.
- `Zenject` — not declared in `package.json`; expected to arrive through `com.fixer33.core`, which depends on `com.fixer33.extenject-fork` (Git URL `https://github.com/Fixer33/ZenjectPackage.git`) (assumed).
- `Unity.TextMeshPro` — part of `com.unity.ugui` in Unity 6 (assumed); not declared.
- `UniTask` — the view service and `ViewShowButton` use it; arrives with core 4.0.0.
- `Unity.Addressables`, `Unity.ResourceManager` — `AssetReferenceGameObject` in variants.
- uGUI (`UnityEngine.UI`), UI Toolkit (`UnityEngine.UIElements`).

Editor asmdef: `com.fixer33.ui-core`, `UnityEditor.UI` (Editor platform only).

### Define symbols
- No `versionDefines` or `defineConstraints`.
- `UNITY_WEBGL` switches `UnifiedTask` between UniTask and `System.Threading.Tasks.Task` in `UIManager` (and in the `InternetPopup` sample).
- `UNITY_EDITOR` guards `UIInstaller.OnValidate` and the UIManager debug context menu.

### Sample-only dependencies (samples have no asmdef, they compile into the project's default assembly)
- DOTween (`DG.Tweening`) — `FadingView`, `PanelScaleView`, and therefore `InternetPopup`, `QuitPopup`.
- Unity Localization (`UnityEngine.Localization`) — `LoadingScreen`, `Paywall`, `SubscriptionButton`.
- UniTask — `LoadingScreen`, `InternetPopup` (WebGL).
- `com.fixer33.core` purchasing/ads types (`IAPProductBase`, `IAdPaywall`, `PaywallType`, `AutomaticAdTrackingService`) — `Paywall`, `SubscriptionButton`.

## 5. Editor tools

No menu items or editor windows. Editor content is a Project Settings page, inspectors and asset menus:
- **Project Settings → Fixer33 → UI Layers** (`UILayersSettingsProvider`): reorderable layer list (Default/Popup can't be removed), band size, sorting range per layer; creates `Assets/Settings/Fixer33/UI Layers.asset` on first open. `UILayerSettingsAsset.Find()` / `GetOrCreate()` for tools.
- `ViewLayerDrawer`: dropdown of the project's layers for `ViewLayer` fields (stores the id, refreshes the stored name after a rename, shows "(missing)" for deleted layers).
- `CustomButtonEditor` (extends `ButtonEditor`, UI Toolkit): hides Unity's transition fields (`m_Transition`, `m_Colors`, `m_SpriteState`, `m_AnimationTriggers`, `m_TargetGraphic`) and draws the module list.
- `SelectableElementEditor`: draws normal fields plus the module list.
- `ModuleListEditorHelper.CreateModuleList(...)`: shared module list UI with **Add Module** (menu of all non-abstract types derived from the module interface, via `TypeCache`), up/down reorder, remove (X), per-module collapse and **Collapse All**, `IsValid` error boxes, and a 100 ms poll to rebuild on undo/redo size changes.
- Property drawers: `GraphicsColorVCDrawer`, `GameObjectToggleVCDrawer`, `CanvasGroupVCDrawer`, `FontVCDrawer`, `GraphicsColorSelectionVisualModuleDrawer`, `CanvasGroupSelectionVisualModuleDrawer`, `FontSelectionVisualModuleDrawer`, `GameObjectToggleSelectionVisualModuleDrawer`, with helpers `VisualComponentEditor` and `SelectionVisualModuleEditor` (toggle + value row, animation settings block). `ScaleVC` and `ScaleSelectionVisualModule` have no custom drawer and use the default field rendering.
- Asset menus: **Create > Installers > UI**; **Create > UI > View collection overrides > Platform / Screen ratio / Platform and screen ratio**.
- Component menus: **UI/Element Selection/Selectable Element**, **UI/Element Selection/Selectable Element Group**.

## 6. Samples and tests

Samples (import via Package Manager > UI Core > Samples):
1. **Basic Canvas Views** (`Samples~/Basic Canvas Views`): `InstantView` (+`InstantCanvasViewParams`), `AnimatedView` (+`AnimatedCanvasViewParams`; Animator with bool `IsVisible`, float `VisibilitySpeed`, state `Visible`, and animation-event methods `AE_OnShown` / `AE_OnHidden`), `FadingView` (+`FadingViewParams`, DOTween fade of a `CanvasGroup`), `PanelScaleView` (+`PanelScaleCanvasViewParams`, DOTween scale of panels). Asset `UI/Animations/ScreenControllerBase.controller` (states Hidden / Show / Visible / Hide with embedded clips).
2. **Additional Canvas Views** (`Samples~/Additional Canvas Views`, requires sample 1): `LoadingScreen` (fake progress bar, rotating backgrounds/hints, localized animated header), `InternetPopup` (shows itself when there is no internet reachability), `QuitPopup`, `Paywall` (subscription paywall registered with `AutomaticAdTrackingService`), `SubscriptionButton`.

Since 2.0.0 the sample view bases show and hide with `SetVisible` (canvas and raycasters, GameObject stays active), `LoadingScreen` implements `ITransitionProgressView` and skips its `Update` while hidden, and `Paywall` overrides `OnValidate` and calls the base. Sample classes live in namespaces `UI.ViewBases` and `UI.Views(.Popups)`, sharing `UI.ViewBases` with the runtime package.

Tests: `Tests/Editor` (`com.fixer33.ui-core.Editor.Tests`, EditMode): the view service with a fake content backend and a synchronous instantiator: per-layer queueing and cancellation, hides-layers-above, self-hide, binding, unknown views, back-stack (per layer, data, skip, dropped on state exit), state-first lookup and shadowing, release on state exit, preload, transition and entry views, destroy-on-hide, multi-instance pooling, sorting order from layer position (and reordering), layer settings, variant selection, canvas view hiding by canvas. Test views live in `Tests/Runtime` (`com.fixer33.ui-core.Tests.Views`, compiled only with `UNITY_INCLUDE_TESTS`), because components can't come from an Editor assembly.

## 7. How projects consume it

1. Add via Package Manager > **Add package from git URL**: `https://github.com/Fixer33/UI-Core.git` (or through the Package Installer, which also installs core's git dependencies).
2. **View service (2.0.0):** open Project Settings → Fixer33 → UI Layers once, add a **Global Views Module** to the `GameStatesConfig` (layers asset, global views) and a **State Views Module** to each state; make view prefabs addressable and reference them from variants. Navigate with an injected `IViewService`. See the Usage Guide, section 2.1.
3. **Legacy:** create a **UI Installer** asset (Create > Installers > UI) and add it to a Zenject context; navigate with `UIManager.Instance.ShowViewAsync<T>()`.
4. Build views by subclassing `UICanvasView<TParams>` (or importing the Basic Canvas Views sample); use `CustomButton` / `SelectableElement` with modules for interactive elements.

## 8. Current state

- **Finished / in use:** UIManager, UIInstaller, canvas views, view collection overrides, selectable elements, custom buttons with modules and editors, utility elements (assumed from CHANGELOG history and completeness of code).
- **Fixed and verified in Unity:** view extensions were not found by the old `GetComponents<IViewExtension>()` lookup; views now use `IViewExtension<IView>` (section 2.4).
- **Deferred:** `UIToolkitView` initialisation inside the manager hierarchy. The fix is in source, but there are no plans to use `UIToolkitView` for now.
- **Still open (see Open Questions):** `AnimatedView` sample clips carry no animation events.
- **Changed in 2.0.0 (was confirmed as intended in 1.x):** the early `return` in `UIManager.ShowViewAsync` when a higher layer holds an alive but invisible view; it deadlocked navigation in HellTower, so the view is now skipped.
- **Back-stack:** done in the view service (2.0.0); the legacy manager keeps the single `PreviousMainView` slot (`BackToPreviousView()` tries the service's back-stack first).
- **Rebuild on layout change:** done in 2.0.0 (Usage Guide 3.15).
- **Legacy forwarders (task 6):** done. `UIInstaller` creates the Legacy scope in the view service; `UIManager` is a facade over `IViewService`; all of it is `[Obsolete]`. See `Migration 1.x to 2.0.md`.
- **Leftovers:** `[AddComponentMenu]` on `FontSelectionVisualModule` and `GameObjectToggleSelectionVisualModule` although they are no longer components; `component is MonoBehaviour mono && mono == null` checks from the MonoBehaviour era; unused `_isObjectAlive` fields in both view bases; file `IMultipleScreenInstance.cs` contains `IMultipleViewInstance`.
- **Docs drift:** CHANGELOG 1.4.0 mentions `StandaloneAnimatedVC` / `StandaloneAnimatedSVM`, which do not exist (the animation logic now lives in `CustomButtonModule` / `SelectableElementModule`). CHANGELOG 1.6.0 is undated and an older `1.0.0` entry appears after `1.0.2`.
- EditMode tests for the view service (see section 6).
