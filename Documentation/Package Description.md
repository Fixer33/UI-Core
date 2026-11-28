# UI Core (`com.fixer33.ui-core`) — Package Description

> Version described: **1.6.0** (`package.json`). Unity **6000.0** or newer.
> Written from the package contents only (code, asmdefs, `package.json`, README, CHANGELOG, samples).
> Anything inferred rather than read directly is marked **(assumed)**. Unclear points are listed in [Open Questions.md](Open%20Questions.md).

## 1. Purpose and audience

UI Core is the shared UI foundation of the author's (GitHub `Fixer33`) family of `com.fixer33.*` Unity packages. It gives a game project:

- a **view manager** (`UIManager`) that registers screens/popups ("views"), switches between them on layers and tracks the previous main view;
- **view base classes** for uGUI Canvas (`UICanvasView`, `UICanvasView<T>`) and UI Toolkit (`UIToolkitView`);
- a **Zenject installer** (`UIInstaller`) that builds the whole UI hierarchy at startup;
- **view extensions**, **declarative navigation buttons** and **view collection overrides** (per platform / screen ratio prefab sets);
- a **selectable element** system and a **custom button** whose visuals are configured through serializable modules, including a "premium" (locked behind a purchase) state;
- a small utility component (`Hyperlink`). `RestoreBtn` moved to `com.fixer33.platform-services` in 1.8.0.

Audience: Unity developers building mobile/PC/WebGL games with Zenject and the `com.fixer33.core` service layer (IAP, ads, platform helpers). The package assumes that stack; it is not a standalone UI library.

## 2. Architecture and main components

Root namespace is `UI` (asmdef `rootNamespace`). Runtime assembly `com.fixer33.ui-core`, editor assembly `com.fixer33.ui-core.Editor`.

```
Runtime/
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
Editor/                             UI.Editor: inspectors and property drawers (UI Toolkit)
Samples~/                           Two importable samples (see section 6)
```

### 2.1 View model

The view contract `IView` (plus `IViewData` and `ViewVisibilityArgs`) is defined in `com.fixer33.core`, not in this package. UI Core provides implementations and the manager.

**`UIManager`** (`SingletonBehaviour<UIManager>` from core, `DontDestroyOnLoad`):
- `static UIManager Create(Type startViewType, params GameObject[] viewPrefabs)` creates a `"UI"` GameObject, adds the manager and instantiates every view prefab as a child.
- In `Start()` every child `IView` is registered; the start view is shown instantly, all others hidden instantly, and the start view becomes the active `Main` layer view.
- Views can also live outside the manager hierarchy: `UICanvasView`/`UIToolkitView` register themselves in `Awake` when they are not children of the manager (`RegisterView` / `UnRegisterView`).
- **Single vs multiple instances.** A view type is registered once, unless it implements `IMultipleViewInstance` (`int GetMultipleViewId()`), in which case several instances are keyed by that id and must be addressed with `multipleViewInstanceId`.
- **Layers.** `UILayer` = `Main(0)`, `Custom1(1)`, `Custom2(2)`, `Popups(3)`, `Custom3(4)`, `Custom4(5)`. One active view per layer. Showing a view on a layer hides any visible view on higher layers, then hides the current view of that layer and shows the new one. If a higher layer still holds a view that is alive but not visible, `ShowViewAsync` stops there: the new view is not shown and `CanBeShown` stays false. The author confirmed this early return is **intended behaviour, not a bug**.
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

### 2.2 Canvas views (`UI.ViewBases.UICanvasView`)

Abstract `MonoBehaviour, IView`, `[RequireComponent(typeof(Canvas))]`, `[DefaultExecutionOrder(100)]`.
- Public API: `Show(onComplete, onHide, data)`, `Hide(onComplete)`, `ShowInstant(data)`, `HideInstant()`, `IsVisible()` (GameObject active **and** `Canvas.enabled`), `IsInHierarchy`, `GameObject`; events `VisibilityChanged`, `ShowStart`, `Shown`, `HideStart`, `Hidden`.
- Subclass must implement `ShowVisually`, `HideVisually`, `ShowInstantVisually`, `HideInstantVisually`.
- Protected helpers: `UIManager`, `Canvas`, `ViewData`, `GetViewData<T>(useCached)`, `SetActive(bool)` (toggles both `Canvas.enabled` and the GameObject), `BackToPreviousView()`, `AddButtonSubscriptions(list)` (add `(Button, UnityAction)` pairs wired in `Awake`), hooks `OnShowStart/OnShown/OnHideStart/OnHidden`.
- **`ViewShowButtonAttribute(Type viewType)`** on a field: in `Awake` the view reflects over its instance fields; a field marked with the attribute must be of type `Button` (error logged otherwise), its view type must implement `IView` (checked in the attribute constructor and again in `Awake`), and a null button logs a warning. Valid buttons call `UIManager.ShowViewAsync(viewType)` on click.

**`UICanvasView<T> where T : UICanvasViewParameters`** seals `Awake/Start/OnDestroy/Show/ShowInstant` and exposes `OnAwakeEarly`, `OnAwakeLate`, `OnStart`, `OnDestroyView`. `Parameters` (serialized `T`) provides:
- `CallAdOnShowStart` (`PlatformSpecification`): an `AutomaticAdRequest` (core) is invoked on every `Show`/`ShowInstant` for those platforms;
- `EnableOnStart` (`Behaviour[]` enabled in `Awake`);
- `CallUnityEvents` + `UnityEvents` (`UICanvasViewUnityEvents`: `OnShowStart`, `OnShown`, `OnHideStart`, `OnHidden`, `OnVisibilityChanged(bool)`).

### 2.3 UI Toolkit views (`UI.ViewBases.UIToolkitView`)

Abstract `MonoBehaviour, IView`, `[RequireComponent(typeof(UIDocument))]`. Visibility is done by toggling the GameObject. Features:
- `[ElementQuery]` / `[ElementQuery("name")]` on fields: the field is filled with `Document.rootVisualElement.Q(name)` on every `OnEnable`. Without a name, `_myField` maps to `MyField`.
- `[ForPlatforms(PlatformSpecification, useVisibility = false)]` on a queried field hides the element on non-matching platforms (`display: none`, or `visible = false` when `useVisibility`).
- Injected `StyleSheet` (from `UIInstaller`) is added to the root element on enable.
- Hooks: `OnEnablePreQuery`, `OnEnableLocal`, `ApplyAnimationStyles`, `OnShowStart/OnShown/OnHideStart/OnHidden`; serialized `_animationTime` delays the "shown" callback.
- Initialisation runs for every view. Under `UIManager` only registration is skipped (fix in source; deferred with `UIToolkitView`, see Open Questions).

### 2.4 View extensions (`UI.ViewExtensions`)

`IViewExtension<out TView>` exposes `View` and internal lifecycle methods `ShowStart/Shown/HideStart/Hidden`. `ViewExtensionBase<TView>` (MonoBehaviour) implements them explicitly and forwards to abstract `OnShowStart/OnShown/OnHideStart/OnHidden`. Non-generic `IViewExtension` and `ViewExtensionBase` exist for `IView`. Both view bases collect extensions with `GetComponents<IViewExtension>()` in `Awake` and notify them around each transition. Because the lifecycle members are `internal`, only `ViewExtensionBase` types can implement the interface from outside the assembly (assumed by language rules). **Known bug (confirmed by the author, to be fixed):** `ViewExtensionBase<TView>` and `ViewExtensionBase` implement only `IViewExtension<TView>`, not the non-generic `IViewExtension`, so that lookup does not find them and their callbacks are not invoked in 1.6.0.

### 2.5 Selectable elements (`UI.ElementSelection`)

- **`SelectableElement`** (component menu **UI/Element Selection/Selectable Element**, execution order -101): pointer click/enter/exit handler with `IsSelected`, `IsHovered`, `IsPremiumState`, `Interactable`, `Selectable`, `SetSelected(bool)`, events `Clicked` and `SelectionStateChanged`, UnityEvents (`SelectableElementUnityEvents.OnSelectionChanged`, `OnPointerClick`). Settings: selected by default, unselect on click, premium. Clicks are delayed by the longest module animation duration (unscaled). `TryGetPayload<T>` / `GetPayload<T>` find a `Behaviour` on the element or its children ("payload"). Runtime overrides: `SetColorOverride`, `SetAlphaOverride`, `SetFontOverride`, `SetToggleOverride`, `SetScaleOverride` per `SelectionVisualState` (`Default`, `Selected`, `Hovered`, `Premium`), and `ClearOverrides()`. Modules are initialised on demand.
- **`SelectableElementGroup`** (menu **UI/Element Selection/Selectable Element Group**, order -100): radio-group behaviour across child elements; `ElementSelected` event, `ActiveSelectedElement`, `Elements`, `RegisterElement`, `DeRegisterElement`, `ClearSelection`, `UpdateElements`, `TryGetWithPayload<T>(out script, out element, predicate)`.
- **Modules** (`[SerializeReference] ISelectableElementVisualModule[]`): base `SelectableElementModule` (animate / duration / unscaled time; coroutine lerp run on the owner). Built-in: `GraphicsColorSelectionVisualModule`, `CanvasGroupSelectionVisualModule` (alpha + interactable/raycast/ignore-parent flags via `CanvasGroupData`), `FontSelectionVisualModule` (TMP font), `GameObjectToggleSelectionVisualModule`, `ScaleSelectionVisualModule`. Optional states use `SelectionModuleState<T>` (`Enabled`, `Value`, `GetValue(default)`).

### 2.6 Custom buttons (`UI.CustomButtons`)

- **`CustomButton : UnityEngine.UI.Button`**: replaces Unity's transition with modules (`[SerializeReference] ICustomButtonVisualComponent[]`). `DoStateTransition` dispatches `OnNormal/OnHighlighted/OnPressed/OnSelected/OnDisabled`; a premium flag switches to `OnPremium`. Left click only; `onClick` is invoked after the longest `ICustomButtonAnimatedVisualComponent.GetAnimationDuration()`. Runtime overrides `SetColorOverride/SetAlphaOverride/SetFontOverride/SetToggleOverride/SetScaleOverride(CustomButtonVisualState, enabled, value)` and `ClearOverrides()`; `CustomButtonVisualState` = `Normal`, `Highlighted`, `Pressed`, `Selected`, `Disabled`, `Premium`.
- **Modules ("VC" = visual component)**: base `CustomButtonModule`; built-in `GraphicsColorVC`, `CanvasGroupVC`, `FontVC`, `GameObjectToggleVC`, `ScaleVC`. Per-state values use `CustomButtonState<T>`.

### 2.7 Premium state (shared by `SelectableElement` and `CustomButton`)

When the `_isPremium` flag is set, the element subscribes to core's `IAP.Initialized` and `IAP.PremiumPurchased`. While `IAP.IsInitialized && IAP.IsPremiumPurchased()` is false the element is in premium (locked) state: premium visuals are applied and a click invokes `new AutomaticAdRequest(true)` (core) instead of the normal click. What that request does (for example opening a paywall) is decided in `com.fixer33.core` (assumed).

### 2.8 Utility elements (`UI.UtilityElements`)

- `Hyperlink` (requires `Button`): opens `LinkInstaller.GetLink(LinkId)` from core.
- Premium state (`CustomButton`, `SelectableElement`) reads core's `PremiumStatus`; ad requests use core's `AutomaticAdRequest` (1.8.0). Both do nothing without `com.fixer33.platform-services`.

## 3. Public API surface and extension points

| Kind | Entry point |
|---|---|
| Bootstrap | `UIInstaller` asset in a Zenject context, or `UIManager.Create(startViewType, prefabs)` directly |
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
- `com.fixer33.core` **2.2.4** — Git URL `https://github.com/Fixer33/PackageCore.git` (from that package's README).

### Assembly references (`com.fixer33.ui-core.asmdef`)
- `com.fixer33.core` — `IView`, `IViewData`, `ViewVisibilityArgs`, `SingletonBehaviour<T>`, `TypeReference<T>`, `PlatformDependentReference<T>`, `PlatformSpecification`, `PlatformUtility`, `IAP`, `AutomaticAdRequest`, `LinkInstaller`, `LinkId`, `IsAlive()` helper.
- `Zenject` — not declared in `package.json`; expected to arrive through `com.fixer33.core`, which depends on `com.fixer33.extenject-fork` (Git URL `https://github.com/Fixer33/ZenjectPackage.git`) (assumed).
- `Unity.TextMeshPro` — part of `com.unity.ugui` in Unity 6 (assumed); not declared.
- `UniTask` — **not declared** anywhere in `package.json`; needed at compile time (used directly only under `UNITY_WEBGL`, but the asmdef reference must resolve) (assumed). Source: `com.cysharp.unitask`.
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

No menu items or editor windows. Editor content is inspectors and asset menus:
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

Sample classes live in namespaces `UI.ViewBases` and `UI.Views(.Popups)`, sharing `UI.ViewBases` with the runtime package.

Tests: **none** (no `Tests` folder or test asmdef).

## 7. How projects consume it

1. Add via Package Manager > **Add package from git URL**: `https://github.com/Fixer33/UI-Core.git`. Make sure `com.fixer33.core` (and through it Extenject) and UniTask are installed.
2. Create a **UI Installer** asset (Create > Installers > UI), assign EventSystem prefab, start view type, view prefabs, optional overrides and style sheet, and add it to a Zenject context's ScriptableObject installers (assumed: a ProjectContext).
3. Build views by subclassing `UICanvasView<TParams>` (or importing the Basic Canvas Views sample) or `UIToolkitView`; navigate with `UIManager.Instance.ShowViewAsync<T>()` or `[ViewShowButton]`.
4. Use `CustomButton` / `SelectableElement` with modules for interactive elements.

## 8. Current state

- **Finished / in use:** UIManager, UIInstaller, canvas views, view collection overrides, selectable elements, custom buttons with modules and editors, utility elements (assumed from CHANGELOG history and completeness of code).
- **Fixed and verified in Unity:** view extensions were not found by the old `GetComponents<IViewExtension>()` lookup; views now use `IViewExtension<IView>` (section 2.4).
- **Deferred:** `UIToolkitView` initialisation inside the manager hierarchy. The fix is in source, but there are no plans to use `UIToolkitView` for now.
- **Still open (see Open Questions):** `AnimatedView` sample clips carry no animation events.
- **Intended (confirmed):** the early `return` in `UIManager.ShowViewAsync` when a higher layer holds an alive but invisible view.
- **TODO in code:** `UICanvasView.BackToPreviousView` — "Change it stack…". Back navigation is single-slot; the author confirmed a stack is planned for the future, not now.
- **Leftovers:** `[AddComponentMenu]` on `FontSelectionVisualModule` and `GameObjectToggleSelectionVisualModule` although they are no longer components; `component is MonoBehaviour mono && mono == null` checks from the MonoBehaviour era; unused `_isObjectAlive` fields in both view bases; file `IMultipleScreenInstance.cs` contains `IMultipleViewInstance`.
- **Docs drift:** CHANGELOG 1.4.0 mentions `StandaloneAnimatedVC` / `StandaloneAnimatedSVM`, which do not exist (the animation logic now lives in `CustomButtonModule` / `SelectableElementModule`). CHANGELOG 1.6.0 is undated and an older `1.0.0` entry appears after `1.0.2`.
- No tests.
