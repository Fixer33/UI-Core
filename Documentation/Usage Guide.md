# UI Core (`com.fixer33.ui-core`) — Usage Guide

> Applies to version **1.6.0** (`package.json`), Unity **6000.0** or newer.
> Written from the package contents (code, asmdefs, `package.json`, README, CHANGELOG, samples).
> Anything inferred rather than read directly from the code is marked **(assumed)**.
> For the architecture overview see [Package Description.md](Package%20Description.md); unresolved points are in [Open Questions.md](Open%20Questions.md).

---

## 1. Installation

### 1.1 Recommended: through `com.fixer33.package-installer`

1. Install the installer itself: **Window > Package Manager > + > Add package from git URL**:
   ```
   https://github.com/Fixer33/PackageInstaller.git
   ```
2. Open **Tools > Fixer33 > Package Installer**.
3. In the **Core** group select:
   - **UI Core** (`com.fixer33.ui-core`, `https://github.com/Fixer33/UI-Core.git`). Its installer entry declares the dependency `com.fixer33.core`, which in turn declares `com.fixer33.extenject-fork`. The installer resolves these dependencies recursively and installs them together.
   - **UniTask** (`com.cysharp.unitask`). It is **not** a declared dependency of UI Core, but the runtime asmdef references `UniTask`, so it must be present for the package to compile. Select it explicitly.
4. Install.

### 1.2 Manual: Git URL

**Window > Package Manager > + > Add package from git URL**:

```
https://github.com/Fixer33/UI-Core.git
```

UPM only resolves what `package.json` declares (`com.fixer33.core` 2.2.4). Install the rest yourself, in this order:

| Package | Git URL | Why |
|---|---|---|
| `com.fixer33.extenject-fork` | `https://github.com/Fixer33/ZenjectPackage.git` | Runtime asmdef references `Zenject` (`UIInstaller`, `[Inject]` in `UIToolkitView`). |
| `com.cysharp.unitask` | `https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask` | Runtime asmdef references `UniTask`. |
| `com.fixer33.core` | `https://github.com/Fixer33/PackageCore.git` | Declared dependency (`IView`, `IAP`, `AutomaticAdRequest`, platform helpers). |

TextMeshPro (`Unity.TextMeshPro`) comes with uGUI in Unity 6 **(assumed)**.

### 1.3 Samples

**Package Manager > UI Core > Samples**:

- **Basic Canvas Views**: `InstantView`, `FadingView`, `PanelScaleView`, `AnimatedView` plus `UI/Animations/ScreenControllerBase.controller`. `FadingView` and `PanelScaleView` need **DOTween** (`DG.Tweening`).
- **Additional Canvas Views** (requires Basic Canvas Views): `LoadingScreen`, `InternetPopup`, `QuitPopup`, `Paywall`, `SubscriptionButton`. These also need **Unity Localization** (`LoadingScreen`, `Paywall`, `SubscriptionButton`), **UniTask** (`LoadingScreen`, `InternetPopup`) and core purchasing/ads types.

Samples have no asmdef; they compile into your project's default assembly and fail to compile if the libraries above are missing.

---

## 2. Minimal setup

The package expects a Zenject context. The quickest path:

1. **Create a view** (section 3.1) on a prefab whose root has a `Canvas` (required by `UICanvasView`). Keep the prefab root **active**.
2. **Create the installer asset**: **Create > Installers > UI** (creates `UIInstaller`). Fill in:
   - *Event System Prefab*: a prefab with an `EventSystem`.
   - *Start View Type*: the view type shown first (a `TypeReference<IView>` field).
   - *Base View Prefabs*: every view prefab. Entries without an `IView` component are cleared by `OnValidate`.
   - *View Collection Overrides*: optional (section 3.8).
   - *Additional UI Style*: optional platform-dependent `StyleSheet` for UI Toolkit views (see pitfall 12 in section 7).
3. **Add the asset to a Zenject context** as a ScriptableObject installer (a `ProjectContext` is the usual choice **(assumed)**).

At startup `UIInstaller.InstallBindings()`:

1. binds the style sheet as `StyleSheet`;
2. picks the first override whose `CanBeUsed()` returns true (otherwise the base prefabs);
3. calls `UIManager.Create(startViewType, prefabs)`, which makes a `"UI"` GameObject (`DontDestroyOnLoad`) with all views as children;
4. instantiates the EventSystem under it and runs `Container.InjectGameObject` on the hierarchy.

In `UIManager.Start()` every child view is registered, the start view is shown instantly and all others are hidden instantly.

**Without Zenject** you can bootstrap directly:

```csharp
using UI;

UIManager.Create(typeof(MainMenuView), mainMenuPrefab, settingsPrefab);
```

You then need your own `EventSystem`, and nothing is injected (UI Toolkit views get no style sheet).

---

## 3. Using the API

Namespaces: `UI` (manager, installer, layers, `IMultipleViewInstance`), `UI.ViewBases`, `UI.ViewExtensions`, `UI.ViewCollectionOverrides`, `UI.ElementSelection`, `UI.ElementSelection.VisualModules`, `UI.CustomButtons`, `UI.UtilityElements`. The view contract `IView`, `IViewData` and `ViewVisibilityArgs` live in `com.fixer33.core` (namespace `UI`).

### 3.1 Write a canvas view

Subclass `UICanvasView` and implement the four visual methods. `SetActive(bool)` toggles both the GameObject and `Canvas.enabled`, which is what `IsVisible()` checks.

```csharp
using System;
using UI.ViewBases;

public class MainMenuView : UICanvasView
{
    protected override void ShowVisually(Action onComplete = null)
    {
        SetActive(true);
        onComplete?.Invoke();   // must be called, the manager waits for it
    }

    protected override void HideVisually(Action onComplete = null)
    {
        SetActive(false);
        onComplete?.Invoke();
    }

    protected override void ShowInstantVisually() => SetActive(true);
    protected override void HideInstantVisually() => SetActive(false);
}
```

Optional hooks: `OnShowStart`, `OnShown`, `OnHideStart`, `OnHidden`, `AddButtonSubscriptions(list)`. Public events: `ShowStart`, `Shown`, `HideStart`, `Hidden`, `VisibilityChanged`.

### 3.2 Views with parameters: `UICanvasView<T>`

`UICanvasView<T> where T : UICanvasViewParameters` adds a serialized `Parameters` object. It **seals** `Awake`, `Start`, `OnDestroy`, `Show` and `ShowInstant`; use `OnAwakeEarly`, `OnAwakeLate`, `OnStart`, `OnDestroyView` instead. Base parameters: `CallAdOnShowStart` (`PlatformSpecification`; invokes an `AutomaticAdRequest` from core on each show), `EnableOnStart` (`Behaviour[]` enabled in `Awake`), `CallUnityEvents` and `UnityEvents` (`OnShowStart`, `OnShown`, `OnHideStart`, `OnHidden`, `OnVisibilityChanged`).

Adapted from the `FadingView` sample:

```csharp
using System;
using UI.ViewBases;
using UnityEngine;

[Serializable]
public class FadingViewParams : UICanvasViewParameters
{
    [field: SerializeField] public float AppearanceTime { get; private set; } = .5f;
}

[RequireComponent(typeof(CanvasGroup))]
public abstract class FadingView : UICanvasView<FadingViewParams>
{
    private CanvasGroup _canvasGroup;

    protected override void OnAwakeEarly()
    {
        _canvasGroup = GetComponent<CanvasGroup>();
    }
    // ShowVisually / HideVisually fade _canvasGroup over Parameters.AppearanceTime
    // ...
}
```

The simplest ready-made base is the sample `InstantView` (`UICanvasView<InstantCanvasViewParams>`).

### 3.3 Navigate between views

`UIManager` is a singleton (`UIManager.Instance`); inside a view use the protected `UIManager` property.

```csharp
using UI;

// Replace the Main layer view with an animated hide + show
UIManager.Instance.ShowViewAsync<SettingsView>();

// Instant switch with a callback
UIManager.Instance.ShowViewAsync<GameplayView>(
    activeViewHideType: VisibilityChangeType.Instant,
    newViewShowType: VisibilityChangeType.Instant,
    newViewShown: () => Debug.Log("Gameplay shown"),
    onError: () => Debug.LogError("GameplayView not registered"));

// Show on the Popups layer (keeps the Main view underneath)
UIManager.Instance.ShowViewAsPopupAsync<QuitPopup>();

// By System.Type
UIManager.Instance.ShowViewAsync(typeof(SettingsView), layer: UILayer.Custom1);
```

- **Layers** (`UILayer`): `Main`, `Custom1`, `Custom2`, `Popups`, `Custom3`, `Custom4`. One active view per layer. Showing a view on a layer first hides visible views on all higher layers, then replaces the active view of that layer.
- **Closing a popup**: call `Hide()` on the view (as the `QuitPopup` sample does). When a view reports "hidden", the manager clears its layer slot.
- **Back**: inside a canvas view call `BackToPreviousView()`; it shows `UIManager.PreviousMainView` (the last view replaced on the Main layer; a single slot, not a stack).
- **Sequencing**: `ShowViewAsync` is `async void`. Use the `newViewShown` callback, `CanBeShown`, `await UIManager.Instance.WaitUntilCanBeShown()` or `ExecuteWhenCanBeShown(Action)`.
- **Lookup**: `GetView<T>(int? multipleViewInstanceId = null)`, `GetView(Type, int?)`.
- **Global event**: `ViewVisibilityChanged` re-raises every registered view's `VisibilityChanged`.

### 3.4 Pass data to a view

`IViewData` (core) is a marker interface; `Get<T>()` casts the data object itself.

```csharp
using UI;
using UI.ViewBases;

public class LevelResultData : IViewData
{
    public int Stars;
}

// caller
UIManager.Instance.ShowViewAsync<LevelResultView>(showData: new LevelResultData { Stars = 3 });

// inside LevelResultView : UICanvasView
protected override void OnShowStart()
{
    var data = GetViewData<LevelResultData>(); // falls back to the last non-null data by default
}
```

`ViewData` (protected) holds the data of the current show call.

### 3.5 Declarative navigation buttons

```csharp
using UI.ViewBases;
using UnityEngine;
using UnityEngine.UI;

public class MainMenuView : InstantView
{
    [SerializeField, ViewShowButton(typeof(SettingsView))]
    private Button _settingsButton;
}
```

In `Awake` the view finds fields with `ViewShowButtonAttribute`, and each valid `Button` calls `UIManager.ShowViewAsync(viewType)` on click (Main layer, default transitions). For anything else, add pairs in `AddButtonSubscriptions`:

```csharp
protected override void AddButtonSubscriptions(List<(Button button, UnityAction onClick)> callbacks)
{
    callbacks.Add((_quitButton, () => UIManager.ShowViewAsPopupAsync<QuitPopup>()));
}
```

### 3.6 Several instances of one view type

Implement `IMultipleViewInstance` and return a unique id. Such views must always be addressed with `multipleViewInstanceId`.

```csharp
public class ShopTabView : InstantView, IMultipleViewInstance
{
    [SerializeField] private int _tabId;
    public int GetMultipleViewId() => _tabId;
}

UIManager.Instance.ShowViewAsync<ShopTabView>(multipleViewInstanceId: 2);
var tab = UIManager.Instance.GetView<ShopTabView>(2);
```

(The interface is declared in the file `IMultipleScreenInstance.cs`.)

### 3.7 Views outside the manager

A `UICanvasView` or `UIToolkitView` that is **not** a child of `UIManager` (for example placed in a scene) hides itself and calls `UIManager.RegisterView(this)` in `Awake` if a manager exists. `UICanvasView` unregisters in `OnDestroy` (`UnRegisterView`).

### 3.8 View collection overrides (per platform / screen ratio)

Create one of:

- **Create > UI > View collection overrides > Platform** (`PlatformViewCollectionOverride`)
- **... > Screen ratio** (`ScreenRatioViewCollectionOverride`, `Screen.width / Screen.height` within min..max)
- **... > Platform and screen ratio** (`PlatformScreenRatioViewCollectionOverride`)

Put replacement prefabs in the asset. `CreateViewPrefabArray` swaps each base prefab for an override prefab with the **same view type** (and same `GetMultipleViewId()` for multi-instance views). Add the asset to the installer's *View Collection Overrides*. Only the first usable override is applied.

### 3.9 UI Toolkit views

```csharp
using UI.ViewBases;
using Core.Utilities;
using UnityEngine.UIElements;

public class HudView : UIToolkitView
{
    [ElementQuery] private Label _scoreLabel;               // queries "ScoreLabel"
    [ElementQuery("pause-button")] private Button _pause;   // explicit name
    [ElementQuery, ForPlatforms(PlatformSpecification.None)] private VisualElement _debugPanel;

    protected override void OnEnableLocal()
    {
        _pause.clicked += () => UIManager.ShowViewAsPopupAsync<PauseView>();
    }
}
```

`UIDocument` is required. Hooks: `OnEnablePreQuery`, `OnEnableLocal`, `ApplyAnimationStyles`, `OnShowStart`, `OnShown`, `OnHideStart`, `OnHidden`. Serialized `_animationTime` delays the "shown" notification. See pitfall 2 in section 7 before using it under `UIManager`. (`PlatformSpecification.None` is used here only as a placeholder value; pick the platforms you need.)

### 3.10 Custom buttons

1. Add the `CustomButton` component (it derives from `UnityEngine.UI.Button`; find it with the **Add Component** search). The inspector hides Unity's transition fields.
2. Under **Visual Components (Modules)** press **Add Module** and pick `GraphicsColorVC`, `CanvasGroupVC`, `FontVC`, `GameObjectToggleVC` or `ScaleVC`. Assign targets; invalid modules show an error box.
3. Use `onClick` as with a normal button. It fires after the longest module animation (`_animate` / `_duration`), on left click only.

Runtime overrides per `CustomButtonVisualState` (`Normal`, `Highlighted`, `Pressed`, `Selected`, `Disabled`, `Premium`):

```csharp
using UI.CustomButtons;

_button.SetColorOverride(CustomButtonVisualState.Highlighted, true, Color.yellow);
_button.SetScaleOverride(CustomButtonVisualState.Pressed, true, Vector3.one * 0.9f);
_button.ClearOverrides();
```

Also `SetAlphaOverride`, `SetFontOverride` (`TMP_FontAsset`), `SetToggleOverride`.

### 3.11 Selectable elements and groups

1. Add **UI > Element Selection > Selectable Element** to each item and add modules (`GraphicsColorSelectionVisualModule`, `CanvasGroupSelectionVisualModule`, `FontSelectionVisualModule`, `GameObjectToggleSelectionVisualModule`, `ScaleSelectionVisualModule`) with **Add Module**.
2. For radio-button behaviour add **UI > Element Selection > Selectable Element Group** on a parent. Children register themselves.

```csharp
using UI.ElementSelection;

_group.ElementSelected += element =>
{
    if (element != null && element.TryGetPayload(out LevelCard card))
        Debug.Log(card.name);
};

if (_group.TryGetWithPayload<LevelCard>(out var card, out var element, c => c.isActiveAndEnabled))
    element.SetSelected(true);

_group.ClearSelection();
```

`SelectableElement` members: `IsSelected`, `IsHovered`, `IsPremiumState`, `Interactable`, `Selectable`, `SetSelected(bool)`, events `Clicked`, `SelectionStateChanged`, `GetPayload<T>()`, `TryGetPayload<T>()`, overrides `SetColorOverride` / `SetAlphaOverride` / `SetFontOverride` / `SetToggleOverride` / `SetScaleOverride` per `SelectionVisualState` (`Default`, `Selected`, `Hovered`, `Premium`) and `ClearOverrides()`. Group members: `ActiveSelectedElement`, `Elements`, `RegisterElement`, `DeRegisterElement`, `UpdateElements`.

### 3.12 Premium (locked) state

Tick *Is Premium* on a `CustomButton` or `SelectableElement`. While core's `IAP.IsInitialized && IAP.IsPremiumPurchased()` is false, premium visuals are applied and a click invokes `new AutomaticAdRequest(true).Invoke()` from core instead of the normal click. What that request shows (an ad or a paywall) is decided by core's ads service **(assumed)**.

### 3.13 Utility components

- `Hyperlink` (needs `Button`): opens `LinkInstaller.GetLink(_linkId)` from core.
- `RestoreBtn` moved to `com.fixer33.platform-services` in 1.8.0. Premium state reads `Core.Services.Monetization.PremiumStatus`; install platform-services for IAP-driven premium and ads.

---

## 4. Editor windows and menu paths

UI Core has **no editor windows** and no `MenuItem`s of its own.

| Where | Path / name |
|---|---|
| Asset menu | **Create > Installers > UI** (`UIInstaller`) |
| Asset menu | **Create > UI > View collection overrides > Platform / Screen ratio / Platform and screen ratio** |
| Add Component | **UI > Element Selection > Selectable Element**, **UI > Element Selection > Selectable Element Group** |
| Component context menu | **Print all registered views** on `UIManager` (Editor only; logs single and multi-instance views) |
| Inspectors | `CustomButton` and `SelectableElement` module list: **Add Module**, reorder, remove (X), collapse, **Collapse All**, `IsValid` error boxes |
| Installer (other package) | **Tools > Fixer33 > Package Installer** (`com.fixer33.package-installer`) |

Reusable editor helper for your own inspectors: `UI.Editor.ModuleListEditorHelper.CreateModuleList(VisualElement root, SerializedProperty listProperty, Type baseModuleType, string title)`.

---

## 5. Configuration and scripting defines

**Serialized configuration**: `UIInstaller` fields (section 2), override assets (3.8), `UICanvasViewParameters` per view (3.2), module settings on buttons and selectable elements (`_animate`, `_duration`, `_useUnscaledTime` plus per-state values).

**Defines**: UI Core's asmdefs have no `versionDefines` or `defineConstraints`, and the package defines no symbols of its own.

| Symbol | Effect |
|---|---|
| `UNITY_WEBGL` | `UIManager.WaitUntilCanBeShown` / `ExecuteWhenCanBeShown` return `UniTask`; otherwise `System.Threading.Tasks.Task`. Same switch in the `InternetPopup` sample. |
| `UNITY_EDITOR` | Enables `UIInstaller.OnValidate` and the **Print all registered views** context menu. |
| `USE_EXTENJECT` (set by `com.fixer33.core`'s asmdef when `com.fixer33.extenject-fork` is installed) | Core's own Zenject-based code depends on it. UI Core references `Zenject` directly, so the fork must be installed either way. |

---

## 6. Extension points

| Goal | How |
|---|---|
| New canvas view | Subclass `UICanvasView` or `UICanvasView<TParams>` (+ `[Serializable]` subclass of `UICanvasViewParameters`) |
| New UI Toolkit view | Subclass `UIToolkitView`; `[ElementQuery]`, `[ForPlatforms]` |
| Multi-instance view | Implement `IMultipleViewInstance` |
| View lifecycle add-on | Subclass `ViewExtensionBase<TView>` / `ViewExtensionBase` (**currently not invoked**, see 7.1) |
| Prefab-set rule | Subclass `UIViewCollectionOverrideBase`, implement `CanBeUsed()`, add `[CreateAssetMenu]` |
| Button visual | Subclass `CustomButtonModule` (or implement `ICustomButtonVisualComponent` / `ICustomButtonAnimatedVisualComponent`) |
| Selection visual | Subclass `SelectableElementModule` (or implement `ISelectableElementVisualModule`) |
| Inspector validation | Override `IsValid(out string errorMessage)` in a module |

Modules are stored with `[SerializeReference]`. To appear in **Add Module** a type must be a non-abstract class implementing the module interface; it is created with `Activator.CreateInstance`, so it needs a public parameterless constructor. Mark it `[Serializable]` so its fields are saved.

### Worked example: a rotation module for `CustomButton`

Modelled on the built-in `ScaleVC`. It uses the base class's `StartAnimation` lerp (coroutine on the owning button; respects `_animate`, `_duration`, `_useUnscaledTime`).

```csharp
using System;
using UI.CustomButtons;
using UnityEngine;

[Serializable]
public class RotationVC : CustomButtonModule
{
    [SerializeField] private Transform _target;
    [SerializeField] private float _normalAngle;
    [SerializeField] private CustomButtonState<float> _highlightedAngle;
    [SerializeField] private CustomButtonState<float> _pressedAngle;

    private float _startAngle, _targetAngle;

    public override void OnNormal()      => Rotate(_normalAngle);
    public override void OnHighlighted() => Rotate(_highlightedAngle.GetValue(_normalAngle));
    public override void OnPressed()     => Rotate(_pressedAngle.GetValue(_normalAngle));
    public override void OnSelected()    => Rotate(_normalAngle);
    public override void OnDisabled()    => Rotate(_normalAngle);
    public override void OnPremium()     => Rotate(_normalAngle);

    public override void ClearOverrides() { } // no runtime overrides in this module

    public override bool IsValid(out string errorMessage)
    {
        errorMessage = _target == null ? "Target Transform is not assigned" : null;
        return _target != null;
    }

    private void Rotate(float angle)
    {
        if (_target == null) return;
        _startAngle = _target.localEulerAngles.z;
        _targetAngle = angle;
        StartAnimation(t =>
        {
            if (_target != null)
                _target.localRotation = Quaternion.Euler(0, 0, Mathf.LerpAngle(_startAngle, _targetAngle, t));
        });
    }
}
```

After compiling, select a `CustomButton`, press **Add Module** and choose **RotationVC**. There is no custom property drawer for it, so it uses default field rendering (like `ScaleVC`). To support the `CustomButton.Set*Override` API, override the matching virtual `Set...Override` method (see `ScaleVC.SetScaleOverride`). A selection module works the same way: subclass `SelectableElementModule` and implement `OnSelectionChanged(bool)`, optionally `OnHoverChanged` / `OnPremium`.

### View extensions (shape of the API)

```csharp
using UI.ViewBases;
using UI.ViewExtensions;

public class AnalyticsViewExt : ViewExtensionBase<UICanvasView>
{
    protected override void OnShowStart() { }
    protected override void OnShown() { }
    protected override void OnHideStart() { }
    protected override void OnHidden() { }
}
```

This compiles, but in 1.6.0 the callbacks are **never called** (known issue 7.1). Until it is fixed, subscribe to the view's public events instead (`UICanvasView.ShowStart`, `Shown`, `HideStart`, `Hidden`, or `VisibilityChanged` on any view):

```csharp
[RequireComponent(typeof(UICanvasView))]
public class AnalyticsHook : MonoBehaviour
{
    private void Awake() => GetComponent<UICanvasView>().Shown += () => Debug.Log($"{name} shown");
}
```

---

## 7. Common pitfalls (code as of 1.6.0)

1. **Fixed and verified in Unity: view extensions were not picked up.** Views previously collected extensions with `GetComponents<IViewExtension>()`, but `ViewExtensionBase<TView>` and `ViewExtensionBase` implement only `IViewExtension<TView>`, not the non-generic `IViewExtension`. Their `OnShowStart/OnShown/OnHideStart/OnHidden` are never invoked. Views now look up `IViewExtension<IView>`, which these classes match through covariance. Implementing `IViewExtension` yourself is not possible from another assembly because its lifecycle members are `internal` **(assumed, by C# rules)**.
2. **`UIToolkitView` under `UIManager` (fix in source; deferred, no plans to use `UIToolkitView` for now).** Previously `Awake` returned early when the view was a child of `UIManager` (the normal case with `UIInstaller`), before element queries and initialisation. `OnEnable` then does nothing: `[ElementQuery]` fields stay null, `[ForPlatforms]` and the injected style sheet are not applied, and the `onShown` callback passed by `Show` is never invoked. Previously, with a regular (animated) show, `UIManager.CanBeShown` stayed false because only that callback resets it, so every later `ShowViewAsync` waited forever. Confirmed by reading the code; the fix is in source and has not been reproduced in Unity. Views placed outside the manager hierarchy initialise normally.
3. **Navigation is fire-and-forget.** `ShowViewAsync` is `async void`; you cannot `await` it. Calls made during a transition wait in `WaitUntilCanBeShown()`, which polls every 100 ms.
4. **`ShowVisually` / `HideVisually` must call `onComplete`.** The manager releases its lock only from that callback. If it is never called, every later navigation waits forever.
5. **Higher layer holding an alive but invisible view.** `ShowViewAsync` sets `CanBeShown` to false, then returns without showing the new view if a higher-layer view is alive but `IsVisible()` is false. `CanBeShown` stays false. The author confirmed this is intended. Close higher-layer views with `Hide()` / `HideInstant()` so their slot is cleared.
6. **Showing the already active view** on a layer logs a warning and does nothing (no callback).
7. **Inactive view prefabs are not registered.** `UIManager.Start` uses `GetComponentsInChildren<IView>()`, which skips inactive GameObjects. Keep prefab roots active; the manager hides them itself.
8. **Start view and single manager.** The start view type is stored in a static field by `UIManager.Create` and read in `Start`. It must be among the prefabs. Creating more than one manager is not covered (`SingletonBehaviour`).
9. **Multi-instance views need an id.** `GetView` / `ShowViewAsync` on an `IMultipleViewInstance` type without `multipleViewInstanceId` logs an error and returns null / calls `onError`. Duplicate ids log an error.
10. **`ViewShowButton` accepts only fields of exact type `Button`.** A `CustomButton` field logs an error and is skipped. The target always opens on the Main layer with default transitions. A null button logs a warning.
11. **Sealed members in `UICanvasView<T>`.** Do not try to override `Awake`, `Start`, `OnDestroy`, `Show`, `ShowInstant`; use `OnAwakeEarly`, `OnAwakeLate`, `OnStart`, `OnDestroyView`. In `UIToolkitView`, `Awake` is `protected` but not `virtual`; declaring `Awake` in a subclass hides it and skips registration.
12. **Style sheet may be null.** `UIInstaller` binds `_additionalUIStyle.Get()` with `FromInstance`. If no sheet is set for the current platform, the bound value is null; whether Zenject accepts that was not verified. Assign a style sheet to be safe **(assumed)**.
13. **Override assets.** Only the first override whose `CanBeUsed()` is true is applied (no combining). An empty slot in an override's prefab list throws in `OnValidate` and in `CreateViewPrefabArray`. Every base prefab entry must be non-null when an override is used.
14. **Missing module types.** If a module class is renamed or deleted, the `[SerializeReference]` entry becomes null ("Missing Type" in the inspector). `CustomButton` initialisation and several `SelectableElement` loops do not null-check and throw `NullReferenceException`.
15. **Click delay.** `CustomButton.onClick` and `SelectableElement.Clicked` fire after the longest module animation duration, using real time even when a module uses scaled time.
16. **Override fallback.** A runtime override set with `enabled = false` falls back to the module's default value, not to the serialized per-state value.
17. **`CanvasGroupSelectionVisualModule.SetAlphaOverride`** forces interactable and block-raycasts on and ignore-parent-groups off.
18. **Hidden animation settings.** The drawers for `FontVC`, `GameObjectToggleVC`, `FontSelectionVisualModule`, `GameObjectToggleSelectionVisualModule` do not show `_animate` / `_duration`. `ScaleVC` and `ScaleSelectionVisualModule` have no custom drawer.
19. **Subclassing `CustomButton` / `SelectableElement`.** The custom inspectors are registered for the exact types only (`[CustomEditor(typeof(CustomButton))]`), so a subclass probably gets the default inspector without the **Add Module** list **(assumed)**.
20. **Premium depends on core IAP.** Premium state reads `IAP.IsInitialized` and `IAP.IsPremiumPurchased()`; with no IAP service configured, a premium element stays locked **(assumed)**.
21. **Back navigation is one step.** `BackToPreviousView()` uses the single `PreviousMainView` slot (Main layer only). A stack is planned for a future version.
22. **Samples.** No asmdef; they need DOTween / Localization / UniTask / core purchasing types. `AnimatedView` finishes transitions only through animation events `AE_OnShown` / `AE_OnHidden`, and the clips in `ScreenControllerBase.controller` contain no events: add them yourself or transitions never complete. Sample types share the namespace `UI.ViewBases` with the runtime.

---

## 8. Working with other `com.fixer33.*` packages

| Package | Git URL | Relationship |
|---|---|---|
| `com.fixer33.core` | `https://github.com/Fixer33/PackageCore.git` | Required (declared 2.2.4). Provides `IView`, `IViewData`, `SingletonBehaviour<T>`, `TypeReference<T>`, `PlatformDependentReference<T>`, `PlatformSpecification`, `IAP`, `AutomaticAdRequest`, `LinkInstaller`. |
| `com.fixer33.extenject-fork` | `https://github.com/Fixer33/ZenjectPackage.git` | Zenject; needed by `UIInstaller` and `UIToolkitView`. Comes in as a dependency of `com.fixer33.core` **(assumed)**. |
| `com.fixer33.package-installer` | `https://github.com/Fixer33/PackageInstaller.git` | Installs UI Core with its dependencies (section 1.1). |

Third-party (not `com.fixer33.*`): UniTask, `https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask`.

---

## 9. Remaining open questions

Still open in [Open Questions.md](Open%20Questions.md) and relevant to usage (numbers match that file):

- **3.** Should `ShowViewAsync` get an awaitable (Task-returning) variant?
- **4.** Is creating a second `UIManager` (e.g. after a scene reload) supported, given the static start view type?
- **5.** Is the 100 ms polling latency in `WaitUntilCanBeShown` intentional?
- **6.** Is the `UIInstaller` style sheet required (null binding with `FromInstance`)?
- **7.** Should several view collection overrides be combinable?
- **8.** `UIViewCollectionOverrideBase.OnValidate` throws on empty slots: known?
- **9.** Fix in source; deferred, no plans to use `UIToolkitView` for now (pitfall 2).
- **10.** Should `UIToolkitView.ShowInstant` notify "shown" only once?
- **11.** Is the non-virtual `UIToolkitView.Awake` intended?
- **13.** Should `ViewShowButtonAttribute` accept `Button` subclasses (e.g. `CustomButton`) and offer layer/popup options?
- **15.** Does `[RequireComponent(typeof(IView))]` on `ViewExtensionBase` have any effect?
- **16.** Is falling back to the default value for disabled overrides intended?
- **17.** Should `CanvasGroupSelectionVisualModule.SetAlphaOverride` keep the serialized flags?
- **18.** Should null module entries be guarded at runtime?
- **20.** Should the animation settings be shown for Font / GameObjectToggle modules?
- **21.** Are drawers for `ScaleVC` / `ScaleSelectionVisualModule` planned?
- **22.** Should the click delay respect scaled time?
- **23.** What exactly does `new AutomaticAdRequest(true).Invoke()` do on a premium click?
- **24.** Does UI Core compile when core's optional IAP/ads services are absent?
- **25.** Should UniTask be a declared dependency or a documented prerequisite?
- **26.** Is relying on the transitive Zenject / TextMeshPro dependencies intended?
- **27.** Is `com.fixer33.core` 2.2.4 the minimum version or should it track the latest?
- **28.** Should samples get an asmdef with define constraints, or a README listing their dependencies?
- **29.** Is the shared `UI.ViewBases` namespace between samples and runtime intended?
- **30.** Should `ScreenControllerBase.controller` ship with the `AE_OnShown` / `AE_OnHidden` animation events?
- **31.** Is the `Paywall.OnValidate` clamp of `_defaultSubBtn` to `Length` (not `Length - 1`) a typo?
