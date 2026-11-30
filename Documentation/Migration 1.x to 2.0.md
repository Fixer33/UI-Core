# UI Core: migrating from 1.x to 2.0

Applies to `com.fixer33.ui-core` 2.0.0 (with `com.fixer33.core` 4.0.0). It follows the migration plan of the Game States design (section 11): **the game keeps running unchanged after the update, then you move to game states and the view service one state at a time.** Nothing here has to be done in one go.

The old API (`UIInstaller`, `UIManager`, `UILayer`, `UIViewCollectionOverrideBase` and its subclasses) is kept for one major version. All of it is marked `[Obsolete]` with a message that points here, so after the update you get warnings, not errors.

## 1. The steps

1. **Update the packages** (`com.fixer33.core` 4.0.0, `com.fixer33.ui-core` 2.0.0; Addressables 2.8.1 and UniTask come in as dependencies). Nothing else to do: the game runs on the **Legacy scope** (section 2).
2. **Add game states** next to the legacy setup: a `GameStatesConfig` with a Global Views module, a *Game States Installer* in the ProjectContext, then states with State Views modules (Game States design, sections 4 and 5; ui-core Usage Guide, section 2.1). Install the **UI Installer after the Game States Installer** (section 2.2).
3. **Move views into states, one state at a time** (section 4). A view that moved is removed from the installer's *Base View Prefabs*, so it is no longer a legacy view. Old and new code can run side by side.
4. **Remove direct ScriptableObject references from view prefabs** (section 5). The build check lists them.
5. **Delete the `UIInstaller` asset** when its prefab list is empty, then replace the remaining `UIManager` calls (section 6) and the `UILayer` enum values (section 7) and delete the override assets (section 8).

## 2. What the game does after the update

### 2.1 The Legacy scope

`UIInstaller` still works with the same fields. When the container is resolved it:

- picks the prefabs exactly as before: the *Base View Prefabs*, replaced by the first override whose `CanBeUsed()` is true (`UIInstaller.SelectViewPrefabs`, same code as before);
- makes **one global scope, "Legacy"**, in the view service. Each prefab becomes a `ViewEntry` (layer Default, one variant that references the prefab **directly**, not through Addressables, `Preload` + `KeepWhileState`, instance id from the prefab for multi-instance views). So nothing has to be moved into Addressables for legacy views;
- instantiates them right away (synchronously, so `UIManager.Instance` and `GetView<T>()` work as soon as the container is resolved, like before), hides them and shows the start view instantly. Views nested inside the prefabs are registered too, as the old manager registered every `IView` under its root;
- creates the `"UI"` object with the `UIManager` facade and the EventSystem (as before). The views themselves now live under a plain `"UI Views"` / `"UI"` root of the view service, in a `Legacy` group, not under the `UIManager` object.

Legacy views go through the same `ViewService` as new ones: `IViewService.Show<T>()` can show a legacy view, `TryGet<T>()` finds it, and they share the layers' current views.

### 2.2 With and without a `GameStatesConfig`

| Project has | What `UIInstaller` does |
|---|---|
| **No** game states config (legacy only) | Binds its own `ViewService` (and the empty global content scope) in the container. Layers: the installer's optional *Layers* asset, else Default and Popup plus Custom1..4. No layout service, so variants are not rebuilt on rotation (legacy views have one variant anyway). `IViewService` is injectable everywhere. |
| A config with a **Global Views module** | Joins the service that module bound: the Legacy scope is added to it. **Install the UI Installer after the Game States Installer** (Zenject's order in the ProjectContext). If the UI Installer runs first it binds its own service and the module binds a second one; the UI Installer then throws "found 2 view services" when the container resolves. |

Without Zenject, `UIManager.Create(startViewType, prefabs)` still works: it makes a standalone service owned by the manager (no injection, as before).

### 2.3 Layers

The legacy enum maps to layers through `ViewLayer.FromLegacy`: `Main` → Default, `Popups` → Popup, `Custom1..4` → layers with the ids and names `Custom1`..`Custom4`.

The service **adds the Custom layers by itself** when legacy code is used: if the layers asset lacks them, the service continues with a runtime copy (not saved, the asset on disk is untouched) that has Custom1 and Custom2 just before Popup and Custom3 and Custom4 just after it, so the order stays **Main, Custom1, Custom2, Popups, Custom3, Custom4**. If you want them in the asset (to move them or give them nicer names), add layers named `Custom1`..`Custom4` yourself in *Project Settings > Fixer33 > UI Layers*; the ids must be exactly those names.

The hiding rules are the legacy ones: the `UIManager` facade hides **every** layer above the one it shows on (not only layers with *Hides layers above*).

Sorting: **legacy views keep the Canvas sorting order of their prefab**, as before (layers did not sort anything in 1.x). A view that moves to a state entry gets `layer position x band size + prefab order (clamped to the band)`. Check prefabs that rely on a large sorting order when you move them.

### 2.4 Views placed in scenes

A `UICanvasView` / `UIToolkitView` that is not made by the service and not under a `UIManager` (for example placed in a scene) still hides itself and calls `UIManager.RegisterView(this)` in `Awake`; the facade registers it with the service as an **external view** of the Legacy scope (the service never destroys it, keeps its sorting order, and `UnRegisterView` removes it). A `UIManager` component placed in a scene with views as children still works too: the children are registered in `Start`, the start view (`UIManager.Create` / installer) is shown, the others are hidden.

## 3. What behaves differently from the old `UIManager`

Almost nothing, on purpose. The differences:

- **Facade, not owner.** `UIManager.Instance` is a facade over the service. Its object no longer has the views as children; code that used `UIManager.Instance.transform` to find views should use `GetView<T>().GameObject`.
- **Start view timing.** It is shown right after the container resolved, not in the first frame's `Start`. A view shown by your code before that wins (the start view is then skipped).
- **No warning for an empty Main layer.** The old manager logged "Active main view has been destroyed" when the layer was empty at the first show. It doesn't.
- **A hidden view is hidden through the service.** If the active view is not visible any more, it is hidden instantly instead of through its animated `Hide`, so `activeViewHidden` is not delayed.
- **Hiding higher layers also follows the layer settings.** On top of the legacy rule, the service hides the layers above a layer that has *Hides layers above* (Default has it) when a view is shown on it, even when the layer was empty. The old manager did not hide higher layers when the layer it showed on was empty.
- **Lazy views.** `GetView<T>()` returns a view only when it is instantiated. All legacy views are (they are preloaded); views of the new scopes may not be.
- **`ShowViewAsync` waits for the layer's queue.** If code calls `IViewService.Show` on a layer at the same time, the facade's show waits for it.
- **Back.** `BackToPreviousView()` first uses the service's back-stack of the view's layer and falls back to `UIManager.PreviousMainView`. The facade itself does not push the back-stack; `PreviousMainView` is still maintained.
- **`ViewShowButton`** targets that belong to the Legacy scope go through `UIManager` (Main layer, default transitions), as before. Targets of states go through the service.
- **A higher layer's view that is alive but invisible no longer blocks navigation.** 1.x returned from `ShowViewAsync` without showing the new view and left `CanBeShown` false forever (every later `ShowViewAsync` waited) when, for example, a popup that closed itself was still playing its hide animation. That view is now skipped and leaves its layer when its hide finishes. Fixed in HellTower's local 1.5.0 first.
- **`WaitUntilCanBeShown` on WebGL** waits in unscaled time, so a paused game (`Time.timeScale = 0`) no longer stalls queued navigation (also from HellTower).
- `SingletonBehaviour<UIManager>` is no longer the base class; `UIManager.Instance` is a plain static property and a second manager logs the same error and is destroyed.

Kept exactly: the order of callbacks (`activeViewHidden` after the old view finished hiding, then the new view's show, then `newViewShown`), `activeViewHidden` only for animated hides, the warning when the view is already active, `onError` and the logged error for unknown views and missing instance ids, `PreviousMainView` for the Main layer, the polling `WaitUntilCanBeShown`.

## 4. Moving views into a state

For each state, one at a time:

1. Make the view prefab **Addressable** and create a `ViewEntry` in the state's State Views module: view type, layer (a `ViewLayer`, replaces the `UILayer` argument of each call), `Load` (`Preload` for views shown right after entering, `Lazy` otherwise), `Keep` (`DestroyOnHide` for big, rarely opened views), variants (section 8).
2. Remove the prefab from the installer's *Base View Prefabs* (and from the override assets).
3. Replace the `UIManager` calls for that view with `IViewService` (section 6), ideally from a state controller, with the data bound through `IBindableView` instead of fields filled in after the show (Game States design, section 5.5).
4. Entry points: the state's entry view replaces "show X when the game starts", and the transition view (usually Loading) replaces custom loading code.

A view can be in the Legacy scope or in a state, not both: the first registry with an entry wins (active state, then Legacy, then Global), so a moved view hides its legacy twin.

## 5. Direct ScriptableObject references

Views loaded through Addressables must not hold direct references to ScriptableObjects (the content build would copy them into the view's bundle; the game and the view would then have different copies). Get services and data by injection, or reference the asset through a controller. The **build check** (core: *Tools > Fixer33 > Content > Check bundle content*, and automatically before every player build) lists every prefab and asset with such a reference and fails the build for duplicated single-instance assets (Game States design, section 7.1). Legacy views are exempt until they move: they are direct references anyway.

## 6. Mapping: old API to new

| Old | New |
|---|---|
| `UIInstaller` asset | `GameStatesInstaller` + `GameStatesConfig`; views in `GlobalViewsModule` (global) and `StateViewsModule` (per state) |
| `_baseViewPrefabs` | `ViewEntry` list with Addressable prefabs |
| `_startViewType` | the initial state's entry view (`GameStateDefinition.EntryView`) |
| `_eventSystemPrefab` | `GlobalViewsModule` EventSystem prefab |
| `_additionalUIStyle` (`StyleSheet` binding) | unchanged for UI Toolkit views (still bound by `UIInstaller`); bind your own `StyleSheet` when the installer is gone |
| `UIManager.Instance` | inject `IViewService` (views get it as `ViewService` property) |
| `UIManager.Create(type, prefabs)` | game states; or keep it for tools and tests |
| `ShowViewAsync<T>()` | `await views.Show<T>()` (or `.Forget()`) |
| `ShowViewAsync<T>(showData: d)` | `views.Show<T>(d)`; the view implements `IBindableView<TData>` |
| `ShowViewAsync<T>(newViewShowType: Instant)` | `views.Show<T>(options: ShowOptions.Instantly)` |
| `activeViewHideType: Instant` | no separate option: `Instant` hides and shows without animation. Hide the old one with `views.Hide<TOld>(instant: true)` first if you need the mix |
| `newViewShown` callback | `await` the call |
| `activeViewHidden` callback | `await views.Hide<TOld>()` before `Show` |
| `onError` callback | the call throws (unknown view, failed load); `.Forget()` logs it |
| `ShowViewAsync<T>(layer: UILayer.X)` | the entry's `Layer` (a `ViewLayer`); `ShowOptions.OnLayer(layer)` only for legacy-style per-call layers |
| `ShowViewAsPopupAsync<T>()` | an entry on the Popup layer, then `views.Show<T>()` |
| `multipleViewInstanceId: n` | `ShowOptions.ForInstance(n)`; `TryGet<T>(out v, n)` |
| `GetView<T>()` | `views.TryGet<T>(out var view)` (only when instantiated; `Warm<T>()` first when needed) |
| `PreviousMainView`, `BackToPreviousView()` | `views.Back(layer)`; the back-stack is per layer and carries the data |
| `RegisterView` / `UnRegisterView` | views are registered by entries; scene views: keep (legacy) or make them prefabs |
| `ViewVisibilityChanged` event | `IViewService.VisibilityChanged` (`IView`, `bool`) |
| `CanBeShown`, `WaitUntilCanBeShown()`, `ExecuteWhenCanBeShown()` | per layer queues: `await views.Show<T>()` returns when it is done |
| `UILayer.Main` / `Popups` | `ViewLayer.Default` / `ViewLayer.Popup` |
| `UILayer.Custom1..4` | your own layers in *Project Settings > Fixer33 > UI Layers* |
| `IMultipleViewInstance` | unchanged (not obsolete); `SetMultipleViewId(int)` is called on each instance |
| `UIViewCollectionOverrideBase` assets | variants on the entry (section 8) |
| `ViewShowButton` | unchanged; the click goes through the service when it knows the target |

## 7. Layers

Replace each `UILayer` value with a `ViewLayer` in the entry that owns the view. Add the layers you use in *Project Settings > Fixer33 > UI Layers* (renaming `Custom1..4` to something meaningful is the point of the migration); Default and Popup always exist and can be moved. The order is free, and the sorting order comes from the list position.

If you want a layer to hide the layers above it, turn on *Hides layers above* for it; the legacy manager did this for every layer.

## 8. View collection overrides become variants

The override assets are replaced by **variants** of the view entry. A variant is a prefab for some platforms (`Platforms`) and a screen layout (`LayoutCondition`). **The first variant that matches wins, the last one is the default**, so list the specific ones first and the base prefab last. Variants are selected per view (an override that only replaced one prefab becomes a second variant on that one entry), and re-evaluated when the screen layout changes (a rotation or a window resize rebuilds a shown view in place).

| Old override asset | Variant |
|---|---|
| `PlatformViewCollectionOverride` (platform) | `ViewVariant` with `Platforms` = the same `PlatformSpecification` (flags can be combined) |
| `ScreenRatioViewCollectionOverride` (min..max of `Screen.width / Screen.height`) | `LayoutCondition` with a short-side ratio range. The old ratio was width / height; the new one is **short side / long side**, so it is the same in both orientations (phones about 0.45-0.56, tablets 0.65-0.8, square 1). A portrait range `a..b` (b <= 1) becomes `ShortSideRatio(a, b, Portrait)`; a landscape range `a..b` (a >= 1) becomes `ShortSideRatio(1/b, 1/a, Landscape)` |
| `PlatformScreenRatioViewCollectionOverride` | both on one variant: `Platforms` and the ratio range |

The first usable override of the old installer maps to the first matching variant of each entry. For example a project with overrides Mobile, Tablet, UWP and YouTube Mobile (in that order of precedence) becomes, per view that has replacements: variants `[YouTube Mobile platform + layout]`, `[UWP]`, `[Tablet: Platforms = mobile platforms, ratio 0.65-1]`, `[Mobile: Platforms = GP | IOS | Samsung, Portrait]`, then the base prefab. Keep the precedence: a variant listed earlier wins.

Differences to watch:

- **Evaluation time.** Overrides were evaluated once at startup; variants follow the current layout, so a view can change variant while the game runs. The rebuild keeps the view's data and its captured UI state (`ICapturableViewState`).
- **Orientation.** The old ratio range implied an orientation; say so explicitly (`Portrait` / `Landscape`) or the variant also matches the other orientation.
- **Platform unknown.** With an unknown platform (`PlatformSpecification.None`) only variants for `ALL` match.
- **Per-build content.** Variants for other platforms are left out of the Addressables player build (Usage Guide, 3.16), so a platform's content only contains its prefabs; the old override assets referenced everything directly and shipped it all.
- `CreateViewPrefabArray` matched multi-instance views by `GetMultipleViewId()`; with variants an entry has one instance id (or "any id"), so make one entry per id and give each its variants.

## 9. Checklist for a project

- [ ] Packages updated, project compiles (obsolete warnings are expected).
- [ ] Start the game: the start view shows; popups, custom layers and overrides behave as before.
- [ ] Game States Installer before the UI Installer in the ProjectContext (if you added a config).
- [ ] Views moved state by state; the installer's list shrinks.
- [ ] `ViewShowButton` targets checked after each move.
- [ ] Prefabs' sorting orders checked after each move (section 2.3).
- [ ] Build check clean (no direct ScriptableObject references, no duplicated assets).
- [ ] `UIInstaller` asset and override assets deleted; no `UIManager` or `UILayer` left (no obsolete warnings).
