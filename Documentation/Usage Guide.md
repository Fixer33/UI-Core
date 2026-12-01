# UI Core (`com.fixer33.ui-core`) — Usage Guide

> Applies to version **2.0.0** (`package.json`), Unity **6000.0** or newer.
> Written from the package contents (code, asmdefs, `package.json`, README, CHANGELOG, samples).
> Anything inferred rather than read directly from the code is marked **(assumed)**.
> For the architecture overview see [Package Description.md](Package%20Description.md); unresolved points are in [Open Questions.md](Open%20Questions.md).
> Updating a project from 1.x: see [Migration 1.x to 2.0.md](Migration%201.x%20to%202.0.md).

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
   - UniTask (`com.cysharp.unitask`) and Addressables come with `com.fixer33.core` 4.0.0 (UniTask through the installer's dependency list, Addressables from the registry).
4. Install.

### 1.2 Manual: Git URL

**Window > Package Manager > + > Add package from git URL**:

```
https://github.com/Fixer33/UI-Core.git
```

UPM only resolves what `package.json` declares (`com.fixer33.core` 4.0.0, `com.unity.addressables` 2.8.1). Install the git dependencies yourself, in this order:

| Package | Git URL | Why |
|---|---|---|
| `com.fixer33.extenject-fork` | `https://github.com/Fixer33/ZenjectPackage.git` | Runtime asmdef references `Zenject` (`UIInstaller`, `[Inject]` in `UIToolkitView`). |
| `com.cysharp.unitask` | `https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask` | Runtime asmdef references `UniTask`. |
| `com.fixer33.core` | `https://github.com/Fixer33/PackageCore.git` | Declared dependency (game states, `ContentScope`, `ScreenLayout`, `IView`, platform helpers). |

TextMeshPro (`Unity.TextMeshPro`) comes with uGUI in Unity 6 **(assumed)**.

### 1.3 Samples

**Package Manager > UI Core > Samples**:

- **Basic Canvas Views**: `InstantView`, `FadingView`, `PanelScaleView`, `AnimatedView` plus `UI/Animations/ScreenControllerBase.controller`. `FadingView` and `PanelScaleView` need **DOTween** (`DG.Tweening`).
- **Additional Canvas Views** (requires Basic Canvas Views): `LoadingScreen`, `InternetPopup`, `QuitPopup`, `Paywall`, `SubscriptionButton`. These also need **Unity Localization** (`LoadingScreen`, `Paywall`, `SubscriptionButton`), **UniTask** (`LoadingScreen`, `InternetPopup`) and core purchasing/ads types.

Samples have no asmdef; they compile into your project's default assembly and fail to compile if the libraries above are missing.

---

## 2. Setup

Two ways to run views. New projects use the **view service** with game states (2.1). Existing projects keep working with the **legacy `UIInstaller` / `UIManager`** (2.2), which now run on top of the view service, and move views over one state at a time ([Migration 1.x to 2.0.md](Migration%201.x%20to%202.0.md)). The legacy API is `[Obsolete]` (warnings only).

### 2.1 View service with game states (2.0.0)

The view service (`ViewService`, interface `IViewService`) shows only the views the current game state needs, loads their prefabs through Addressables and releases them when the state ends. It needs `com.fixer33.core` 4.0.0's game states (`GameStatesConfig`, `GameStatesInstaller`).

1. **UI layers.** Open **Edit > Project Settings > Fixer33 > UI Layers**. The first open creates `Assets/Settings/Fixer33/UI Layers.asset`. Default and Popup always exist; add your own (HUD, Overlay, ...), drag to reorder (any layer, Default and Popup included, can go anywhere), and tick **Hides layers above** where showing a view should close the views on higher layers (Default has it on by default). Sorting order = list position × band size (100 by default).
2. **Global views.** On your `GameStatesConfig`, press **Add module** and pick **Global Views Module**. Assign the UI Layers asset, optionally an EventSystem prefab (instantiated under the UI root when the scene has none), and the global views (Loading, Blank, Paywall, ...). The module binds `ViewService` as `IViewService` and as the state machine's `IStateTransitionPresenter`.
3. **State views.** On each `GameStateDefinition`, add a **State Views Module** and list the state's views.
4. **Make each view prefab addressable** and reference it from a variant (below). The view's root needs a `Canvas`, a `CanvasScaler` and a `GraphicRaycaster` (the view base adds missing ones in Prefab Mode).
5. Set the config's **Default Transition View** (usually the Loading view, which must be a global view) and each state's **Entry View** as before.

A view entry (`ViewEntry`):

| Field | Meaning |
|---|---|
| Type | The view type (`TypeReference<IView>`) |
| Instance Id / Any Instance Id / Pool Capacity | Only for `IMultipleViewInstance` types (3.6) |
| Layer | A UI layer from the project list (`ViewLayer`, dropdown) |
| Load | `Lazy` (on first `Show`/`Warm`) or `Preload` (instantiated hidden while the state is entered; global ones when the game starts; re-created right away when a layout change replaces a hidden instance). Use `Preload` for views that register or show themselves |
| Keep | `KeepWhileState` (kept hidden until the state exits; global views live all session) or `DestroyOnHide` (destroyed and released when hidden) |
| Variants | `ViewVariant[]`: platforms (`PlatformSpecification`, default ALL), layout condition (`Any`/`Portrait`/`Landscape`, optionally a short side / long side ratio range such as 0.65-1 for tablets) and the prefab (`AssetReferenceGameObject`). **The first match wins; the last one is the default.** |

How it runs:

- Views are parented under a plain `UI` object (no Canvas), so every view canvas stays a root canvas and its own `CanvasScaler` works.
- A view is loaded through its scope's `ContentScope`, instantiated with `InstantiateAsync` under an inactive staging object, injected from its scope's container (the state's for state views, so state-only bindings are available), then activated and hidden.
- Lookups go **state first, then global**: a state entry for a type shadows a global one.
- Leaving a state hides its views, destroys them, drops them from the back-stacks and releases their prefabs; the state's `ContentScope` releases the rest.
- Variants are picked with `PlatformUtility.CurrentPlatform` and the current `ScreenLayout` (`IScreenLayoutService`), so switching the platform in the editor switches variants. For YouTube Playables use `YouTubeMobile` / `YouTubeDesktop` (or `YouTube` for both); in the editor, *Tools > Platform Simulation > Simulate YouTube* (core) and a portrait or landscape Game view pick the form factor when Play Mode starts. When the layout changes at runtime (rotation, window or Game view resize), views whose selected variant changed are rebuilt (section 3.15).

### 2.2 Legacy setup (`UIManager`)

Still supported in 2.0.0, `[Obsolete]`. **As implemented:** `UIInstaller` and `UIManager` forward to the view service, so an existing project keeps running unchanged after the update.

- `UIInstaller` makes one global **Legacy scope** in the view service: its prefabs (plus the first usable override) as view entries with **direct prefab references** (no Addressables), layer Default, `Preload` + `KeepWhileState`. They are instantiated synchronously when the container resolves and the start view is shown instantly.
- `UIManager` is a facade over `IViewService` with the old API and the old behaviour (layer rules, callback order, instant/regular types, multi-instance ids). Views placed in scenes register themselves as before.
- **With a `GameStatesConfig`** (a Global Views module bound a view service), the Legacy scope joins that service. **Install the UI Installer after the Game States Installer.** **Without a config** the installer binds its own view service (optional *Layers* field on the installer: empty means Default and Popup plus the legacy layers), so legacy-only projects work alone, and `IViewService` can be injected anyway.
- Custom1..4 are added to the layers automatically, in the old order (Main, Custom1, Custom2, Popups, Custom3, Custom4), in a runtime copy of the layers asset; the asset is not changed. Legacy views keep the sorting order of their prefab.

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
3. binds a view service when the container has none, and makes the `"UI"` GameObject (`DontDestroyOnLoad`) with the `UIManager` facade and the EventSystem;
4. when the container resolves, attaches the Legacy scope (the prefabs from step 2), preloads it (all views are instantiated at once and hidden), registers views nested inside the prefabs and shows the start view instantly.

The views live under the view service's root, not under the `UIManager` object. A `UIManager` component placed in a scene with views as children still registers them in `Start()` (start view shown, others hidden).

**Without Zenject** you can bootstrap directly:

```csharp
using UI;

UIManager.Create(typeof(MainMenuView), mainMenuPrefab, settingsPrefab);
```

This makes a standalone view service owned by the manager. You then need your own `EventSystem`, and nothing is injected (UI Toolkit views get no style sheet).

---

## 3. Using the API

Namespaces: `UI` (view service, view entries and variants, UI layers, view modules, legacy manager and installer, `IMultipleViewInstance`), `UI.ViewBases`, `UI.ViewExtensions`, `UI.ViewCollectionOverrides`, `UI.ElementSelection`, `UI.ElementSelection.VisualModules`, `UI.CustomButtons`, `UI.UtilityElements`. The view contract `IView`, `IViewData` and `ViewVisibilityArgs` live in `com.fixer33.core` (namespace `UI`).

### 3.1 Write a canvas view

Subclass `UICanvasView` and implement the four visual methods. Show and hide with `SetVisible(bool)`: it turns the view's canvases and graphic raycasters on or off and **keeps the GameObject active** (no OnEnable/OnDisable, no layout rebuild). `IsVisible()` checks the GameObject and `Canvas.enabled`. The older `SetActive(bool)` helper now does the same as `SetVisible`.

The view prefab's root is a root `Canvas` with its own `CanvasScaler` and `GraphicRaycaster`, so each view picks its own scale mode. In Prefab Mode the base's `OnValidate` adds a missing scaler or raycaster, and a `GraphicRaycaster` to any nested canvas that holds buttons or other selectables (without one they get no clicks), and logs a warning. Prefab instances in scenes only get the warning.

```csharp
using System;
using UI.ViewBases;

public class MainMenuView : UICanvasView
{
    protected override void ShowVisually(Action onComplete = null)
    {
        SetVisible(true);
        onComplete?.Invoke();   // must be called, the layer's next request waits for it
    }

    protected override void HideVisually(Action onComplete = null)
    {
        SetVisible(false);
        onComplete?.Invoke();
    }

    protected override void ShowInstantVisually() => SetVisible(true);
    protected override void HideInstantVisually() => SetVisible(false);
}
```

Optional hooks: `OnShowStart`, `OnShown`, `OnHideStart`, `OnHidden`, `AddButtonSubscriptions(list)`, `CaptureState` / `RestoreState` (3.14). Public events: `ShowStart`, `Shown`, `HideStart`, `Hidden`, `VisibilityChanged`. If your view declares `OnValidate`, make it `protected override` and call `base.OnValidate()`.

Hidden views stay active, so `Update` keeps running; return early when `IsVisible()` is false (the `LoadingScreen` sample does).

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

#### With the view service

Inject `IViewService` (controllers, or views through the protected `ViewService` property).

```csharp
using Cysharp.Threading.Tasks;
using UI;
using Zenject;

public class MenuController
{
    [Inject] private IViewService _views;

    public async UniTask OpenSettings()
    {
        var settings = await _views.Show<SettingsView>();      // completes when shown
        await _views.Show<QuitPopup>(options: ShowOptions.Instantly);
        await _views.Hide<QuitPopup>();
        await _views.Back();                                   // previous view of the Default layer
        await _views.Warm<ShopView>();                         // load + instantiate hidden, ahead of time
        if (_views.TryGet<ShopView>(out var shop)) { }         // only if instantiated
    }
}
```

- **Layers.** A view's layer comes from its entry. Each layer has one current view. Showing a view hides the layer's current view (pushing it onto the layer's back-stack unless `ShowOptions.SkipBackStack`) and, when the layer has **Hides layers above**, the views of every higher layer.
- **Order.** Requests on one layer run one after another in call order (each one awaits the previous one; no polling). Different layers don't block each other. A request cancelled while it waits is dropped.
- **Back.** `Back(layer)` hides the current view of the layer and shows the previous one with the data it was shown with. It returns false when the back-stack is empty. Views of a state that exited are dropped from the back-stacks. Inside a canvas view, `BackToPreviousView()` calls `Back` for the view's own layer.
- **Closing from inside.** A view that hides itself (`Hide()`, e.g. a close button) leaves its layer; the service notices through `VisibilityChanged`.
- **Events.** `IViewService.VisibilityChanged(view, visible)`; `IViewService.ViewRebuilt(old, new)` after a layout change replaced a visible view (section 3.15).
- **Don't cache views in controllers.** A view instance can be replaced at any time (layout change, `DestroyOnHide`, state exit). Resolve it through `IViewService` when you need it (`TryGet<T>`, or the result of `Show<T>`), and if you subscribe to a view's own events, move the subscription in `ViewRebuilt`.
- **Errors.** `Show` of a view that has no entry in the active state or global scope fails with `InvalidOperationException`; a failed load with `ContentLoadException`. Fire-and-forget calls (`.Forget()`) log them.

#### With the legacy `UIManager` (`[Obsolete]`)

`UIManager` is a singleton (`UIManager.Instance`) and a facade over the view service; inside a view use the protected `UIManager` property. The mapping to `IViewService` is in [Migration 1.x to 2.0.md](Migration%201.x%20to%202.0.md).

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

With the view service, pass data to `Show` (`_views.Show<LevelResultView>(new LevelResultData { Stars = 3 })`). A view that implements `IBindableView<TData>` (core) gets it typed through `Bind(TData)` before it is shown, and again when a shown view is shown with new data. Bind only displays data; the controller owns it, so the view can be destroyed and recreated at any time. `Show` without data doesn't call `Bind`, so a controller can bind through `TryGet` first.

```csharp
public class LevelResultView : InstantView, IBindableView<LevelResultData>
{
    [SerializeField] private TMP_Text _stars;

    public void Bind(LevelResultData data) => _stars.text = data?.Stars.ToString() ?? "";
}
```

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

In `Awake` the view finds fields with `ViewShowButtonAttribute` (the reflection runs once per view type and is cached). Each valid button (a `Button` or a subclass such as `CustomButton`) calls `IViewService.Show(viewType)` on click when the view service knows the target, else `UIManager.ShowViewAsync(viewType)`. The target opens on its own layer. For anything else, add pairs in `AddButtonSubscriptions`:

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

With the view service, an entry for a multi-instance type serves one id (**Instance Id**), or every id that has no entry of its own (**Any Instance Id**). Show one with `_views.Show<ShopTabView>(options: ShowOptions.ForInstance(2))`; `TryGet<ShopTabView>(out var tab, 2)`. The service calls `SetMultipleViewId(id)` (a new default method on `IMultipleViewInstance`) on each instance it creates or reuses: store it and return it from `GetMultipleViewId()`. Hidden instances of an "any id" entry with **Keep = DestroyOnHide** go back to a pool (up to **Pool Capacity**) and are reused for other ids.

### 3.7 Views outside the manager

A `UICanvasView` or `UIToolkitView` that was **not** made by the view service and is not a child of `UIManager` (for example placed in a scene) hides itself and calls `UIManager.RegisterView(this)` in `Awake` if a manager exists. The facade registers it with the service as an external view of the Legacy scope: the service shows and hides it, but never destroys it and doesn't change its sorting order. `UICanvasView` unregisters in `OnDestroy` (`UnRegisterView`). Views the service made are recognized by their parent (the service's root) and never register.

### 3.8 View collection overrides (per platform / screen ratio)

Legacy (`UIInstaller` only, `[Obsolete]`; the selection code is unchanged: `UIInstaller.SelectViewPrefabs`). With the view service, use **variants** on the view entry instead (section 2.1): Mobile → `{GP|IOS|Samsung, Portrait}`, Tablet → `{..., ratio 0.65-1}`, UWP → `{UWP}`, with the base prefab as the last variant. Mapping details (the old ratio is width / height, the new one short side / long side): [Migration 1.x to 2.0.md](Migration%201.x%20to%202.0.md), section 8.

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

### 3.14 UI layers in code, captured state, transition views

- **Layers.** `ViewLayer` is a struct (stable id + name); `ViewLayer.Default` and `ViewLayer.Popup` always exist and `default(ViewLayer)` is Default. In the Inspector it is a dropdown of the project's layers. `UILayerSettings` gives `IndexOf`, `GetBaseSortingOrder`, `GetSortingOrder(layer, orderInLayer)` and `Move(layer, index)`. A view's canvas gets `layer base + its prefab's own sorting order` (kept inside the band); reordering the list re-sorts live views. `ViewLayer.FromLegacy(UILayer)` maps the old enum (`Main` → Default, `Popups` → Popup, `Custom1..4` → layers with those ids). These are UI layers only, separate from Unity's GameObject layers and Sorting Layers.
- **Captured state.** UI-local state that should survive a rebuild (scroll position, selected tab, text field contents): override `CaptureState()` / `RestoreState(object)` on a canvas view, or implement core's `ICapturableViewState`.
- **Transition views.** The view service presents the state machine's transition view (with `StateTransitionViewData`) and entry view. A transition view must be a **global** view. If it implements `ITransitionProgressView`, it gets `SetProgress(0..1)` during the transition (the `LoadingScreen` sample does).

### 3.15 Rebuild on layout change

Core's `IScreenLayoutService` raises `LayoutChanged` at the end of the frame in which the screen (or, in Play Mode in the editor, the Game view) was resized, rotated, or its safe area moved. The view service then checks every instantiated view: if `ViewVariantSelector` now picks another variant of its entry,

- **visible view:** its state is captured (`ICapturableViewState`), the new variant is loaded through the same scope's `ContentScope`, instantiated hidden and injected, bound again with the data the view was last shown with (`IBindableView`), its state restored, then the new instance is shown instantly and the old one destroyed in the same frame. The old prefab load is released. The layer's current view, back-stack and sorting point at the new instance. `ViewRebuilt(old, new)` is raised.
- **hidden view:** destroyed and its prefab released; the next `Show` creates the right variant (also through `Back`).
- **hidden `Preload` view:** destroyed and released the same way, then a new hidden instance of the new variant is created right away, as when its state started. Views that register themselves when created (a paywall the ad service shows) or show themselves (a no-internet popup) keep working after a rotation. Mark such views `Preload`.
- **pooled instances** (multi-instance "any id" entries) of the old variant are destroyed.
- **same variant** (only the size changed): nothing happens; the `CanvasScaler` handles it.

Details:

- **Data.** Only data passed to `Show(data)` (or `Back`) is re-bound. Data a controller bound itself (`TryGet` + `Bind`) is not known to the service: bind it again in `ViewRebuilt`.
- **Events.** The old instance is not hidden through `IView` (no `Hide` / `VisibilityChanged(false)`), so closing logic doesn't run; the new one gets `ShowInstant(lastData)`. `UICanvasView.IsShowingAfterRebuild` is true during that call: show side effects that must not repeat (ads, analytics, sounds) can skip it. The automatic ad request on show start skips it. `ShowStart` / `Shown` and their UnityEvents still fire on the new instance.
- **Queue.** A rebuild runs in its layer's queue: it waits for a show or hide in flight on that layer and the next request waits until the swap is done. Layout changes during a rebuild are coalesced into one more check afterwards; a build that no longer matches the layout when it finishes is thrown away.
- **State exit.** Leaving the state cancels a rebuild of its views; nothing is left behind.
- **Failure.** If the new variant fails to load or instantiate, the old instance stays (error logged).
- **Editor.** Resizing the Game view or picking another resolution in Play Mode runs the same path, so rotation can be tested without a device.

```csharp
public class HudController : IInitializable, IDisposable
{
    [Inject] private IViewService _views;
    [Inject] private HudModel _model;

    public void Initialize() => _views.ViewRebuilt += OnViewRebuilt;
    public void Dispose() => _views.ViewRebuilt -= OnViewRebuilt;

    private void OnViewRebuilt(IView old, IView created)
    {
        if (created is HudView hud)
            hud.Bind(_model); // data this controller bound itself
    }
}
```

### 3.16 Platform variants and the content build

`ViewVariant.Platforms` also decides what ships. For a player build, variants that don't include the target platform are left out of the Addressables content: a Windows build doesn't contain the mobile prefabs and an iOS build doesn't contain the UWP ones. The target is mapped like `PlatformUtility` does (Android is Google Play, or Samsung when `SAMSUNG_BUILD` is defined; WebGL is `WebDesktop`, or with `YOUTUBE_BUILD` both `YouTubeMobile` and `YouTubeDesktop`, because a YouTube build picks its form factor at startup; other targets, like Linux, filter nothing). A YouTube build therefore keeps `YouTubeMobile` and `YouTubeDesktop` variants and drops `WebDesktop`/`WebMobile`-only ones. Layout-only variants (portrait, landscape, aspect ratio) always stay.

How it works: the prefabs' Addressables entries are removed from their groups before the content build and put back after it, so build with *File > Build Profiles* or `BuildPipeline.BuildPlayer`. Building from the Addressables Groups window is **not** filtered; use *Tools > Fixer33 > Content > Build Addressables for active platform (filtered)* instead. *Check view variants for active platform* lists what would be left out.

Rules: a prefab stays when any kept variant of any view also uses it; a prefab that is Addressable only through a folder entry can't be filtered (a warning names it); a prefab that something else references by address or `AssetReference` is not detected, so don't share prefabs of other platforms with non-view code. Switching the editor platform needs nothing else: the filter reads the active build target when it runs.

---

## 4. Editor windows and menu paths

UI Core has no editor windows.

| Where | Path / name |
|---|---|
| Project Settings | **Fixer33 > UI Layers**: ordered, drag-reorderable list of UI layers, band size, "Hides layers above" per layer. Creates `Assets/Settings/Fixer33/UI Layers.asset` on first open |
| Asset menu | **Create > UI > UI Layers** (`UILayerSettings`; usually created by the settings page instead) |
| Game states config / state inspectors (core) | **Add module > Global Views Module** / **State Views Module** |
| Asset menu | **Create > Installers > UI** (`UIInstaller`) |
| Asset menu | **Create > UI > View collection overrides > Platform / Screen ratio / Platform and screen ratio** |
| Add Component | **UI > Element Selection > Selectable Element**, **UI > Element Selection > Selectable Element Group** |
| Component context menu | **Print all registered views** on `UIManager` (Editor only; logs single and multi-instance views) |
| Inspectors | `CustomButton` and `SelectableElement` module list: **Add Module**, reorder, remove (X), collapse, **Collapse All**, `IsValid` error boxes |
| *Tools > Fixer33 > Content* | **Check view variants for active platform** (dry run of the variant filter), **Build Addressables for active platform (filtered)** |
| Installer (other package) | **Tools > Fixer33 > Package Installer** (`com.fixer33.package-installer`) |

Reusable editor helper for your own inspectors: `UI.Editor.ModuleListEditorHelper.CreateModuleList(VisualElement root, SerializedProperty listProperty, Type baseModuleType, string title)`.

---

## 5. Configuration and scripting defines

**Serialized configuration**: the UI Layers asset (Project Settings), the Global Views / State Views modules (section 2.1), `UIInstaller` fields (section 2.2), override assets (3.8), `UICanvasViewParameters` per view (3.2), module settings on buttons and selectable elements (`_animate`, `_duration`, `_useUnscaledTime` plus per-state values).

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
| Multi-instance view | Implement `IMultipleViewInstance` (and `SetMultipleViewId` for the view service) |
| Typed view data | Implement core's `IBindableView<TData>` on the view |
| UI state kept across rebuilds | Override `CaptureState` / `RestoreState`, or implement `ICapturableViewState` |
| Transition progress | Implement `ITransitionProgressView` on the transition view |
| Instantiation (tests, custom pooling) | Bind your own `IViewInstantiator` in the global container |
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

## 7. Common pitfalls

With the view service (2.0.0):

- **Transition views must be global views.** A transition view found only in a state fails the transition (`InvalidOperationException`).
- **`ShowVisually` / `HideVisually` must call `onComplete`.** The layer's next request waits for it; a view that never calls it blocks its layer (other layers keep working).
- **One current view per layer.** Views that must stay visible together go on different layers.
- **Hidden views stay active.** Their `Update` keeps running; check `IsVisible()`.
- **Cached view references go stale on a layout change.** A rotation can replace a view with a new instance of another variant. Resolve views through `IViewService` or refresh them in `ViewRebuilt`.
- **Keep UI-local state capturable.** Anything not bound from data or restored through `CaptureState` / `RestoreState` resets when a view is rebuilt.
- **Own `OnValidate` in a canvas view** hides the base's (compiler warning CS0114) and turns off the canvas checks: use `protected override void OnValidate()` and call `base.OnValidate()`.
- **Prefabs must be addressable** and referenced through a variant; views get services by injection, not through serialized references to stateful ScriptableObjects (Game States design, §7.1).

With the legacy `UIManager` (code as of 1.6.0):

1. **Fixed and verified in Unity: view extensions were not picked up.** Views previously collected extensions with `GetComponents<IViewExtension>()`, but `ViewExtensionBase<TView>` and `ViewExtensionBase` implement only `IViewExtension<TView>`, not the non-generic `IViewExtension`. Their `OnShowStart/OnShown/OnHideStart/OnHidden` are never invoked. Views now look up `IViewExtension<IView>`, which these classes match through covariance. Implementing `IViewExtension` yourself is not possible from another assembly because its lifecycle members are `internal` **(assumed, by C# rules)**.
2. **`UIToolkitView` under `UIManager` (fix in source; deferred, no plans to use `UIToolkitView` for now).** Previously `Awake` returned early when the view was a child of `UIManager` (the normal case with `UIInstaller`), before element queries and initialisation. `OnEnable` then does nothing: `[ElementQuery]` fields stay null, `[ForPlatforms]` and the injected style sheet are not applied, and the `onShown` callback passed by `Show` is never invoked. Previously, with a regular (animated) show, `UIManager.CanBeShown` stayed false because only that callback resets it, so every later `ShowViewAsync` waited forever. Confirmed by reading the code; the fix is in source and has not been reproduced in Unity. Views placed outside the manager hierarchy initialise normally.
3. **Navigation is fire-and-forget.** `ShowViewAsync` is `async void`; you cannot `await` it. Calls made during a transition wait in `WaitUntilCanBeShown()`, which polls every 100 ms (on WebGL in unscaled time, so a paused game with `Time.timeScale = 0` doesn't stall it).
4. **`ShowVisually` / `HideVisually` must call `onComplete`.** The manager releases its lock only from that callback. If it is never called, every later navigation waits forever.
5. **Higher layer holding an alive but invisible view** (2.0.0, fixed in HellTower first). A higher-layer view that is alive but not visible, typically a popup that closed itself and is still playing its hide animation (fading and scaling views report `IsVisible() == false` while hiding), is skipped: it finishes its own hide and leaves its layer. Before, `ShowViewAsync` returned there without showing the new view and left `CanBeShown` false, so every later `ShowViewAsync` waited forever.
6. **Showing the already active view** on a layer logs a warning and does nothing (no callback).
7. **Inactive view prefabs are not registered.** `UIManager.Start` uses `GetComponentsInChildren<IView>()`, which skips inactive GameObjects. Keep prefab roots active; the manager hides them itself.
8. **Start view and single manager.** The start view type is stored in a static field (set by the installer and `UIManager.Create`) and read by the manager's `Start` for views placed under a scene manager; the installer shows its start view itself. It must be among the prefabs. A second manager logs an error and is destroyed.
9. **Multi-instance views need an id.** `GetView` / `ShowViewAsync` on an `IMultipleViewInstance` type without `multipleViewInstanceId` logs an error and returns null / calls `onError`. Duplicate ids log an error.
10. **`ViewShowButton`** now accepts `Button` subclasses (2.0.0). Targets of the Legacy scope go through the legacy manager: always the Main layer with default transitions. Other targets go through the view service. A null button logs a warning.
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
21. **Back navigation is one step with the legacy manager.** `BackToPreviousView()` uses the layer's back-stack of the view service when it has an entry, else the single `PreviousMainView` slot (Main layer only); the facade doesn't fill the back-stack.
22. **Samples.** No asmdef; they need DOTween / Localization / UniTask / core purchasing types. `AnimatedView` finishes transitions only through animation events `AE_OnShown` / `AE_OnHidden`, and the clips in `ScreenControllerBase.controller` contain no events: add them yourself or transitions never complete. Sample types share the namespace `UI.ViewBases` with the runtime.
23. **UI Installer order.** Install `UIInstaller` after the Game States Installer (it joins that service; the other order gives two services and an error when the container resolves).
24. **Legacy sorting order.** Legacy views keep their prefab's Canvas sorting order; views of entries get `layer position x band size + prefab order (clamped to the band)`. Check the prefabs when a view moves.

---

## 8. Working with other `com.fixer33.*` packages

| Package | Git URL | Relationship |
|---|---|---|
| `com.fixer33.core` | `https://github.com/Fixer33/PackageCore.git` | Required (declared 4.0.0). Provides game states (`GameStatesConfig`, modules, `IStateTransitionPresenter`), `ContentScope`, `ScreenLayout`, `IView`, `IViewData`, `IBindableView`, `ICapturableViewState`, `SingletonBehaviour<T>`, `TypeReference<T>`, `PlatformSpecification`, `AutomaticAdRequest`, `LinkInstaller`. |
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
