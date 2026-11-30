# UI Core (`com.fixer33.ui-core`) — Open Questions

> Things that could not be settled from the package contents alone. Each item says what was found and why it is ambiguous. See [Package Description.md](Package%20Description.md) for the overall description.

## View manager (`UIManager`)

(Items 1 and 2 are answered; see the Answered section at the end.)

3. **`async void` navigation.** `ShowViewAsync` is fire-and-forget; callers cannot await completion. Is a Task-returning variant wanted?
4. **Static `_startViewType`.** Set by `UIManager.Create` and read in `Start`. Only one manager is expected (singleton); is creating a second manager (e.g. after a scene reload) a supported case?
5. **Polling interval.** `WaitUntilCanBeShown` polls every 100 ms, which adds up to 100 ms latency to queued navigation. Intentional?

## Installer and overrides

6. **Null style sheet.** `UIInstaller.InstallBindings` binds `_additionalUIStyle.Get()` with `FromInstance`. If no style sheet is set for the current platform the value is null; whether Zenject accepts a null instance here was not verified. Is the style sheet required?
7. **Override selection.** Only the first override whose `CanBeUsed()` is true is applied; overrides cannot be combined. Intended?
8. **`UIViewCollectionOverrideBase.OnValidate`** dereferences each entry of `_viewPrefabOverrides` without a null check (an empty slot throws in the editor). Known?

## View bases

9. **`UIToolkitView` initialisation (fix in source; deferred, no plans to use `UIToolkitView` for now).** `Awake` used to return before initialisation when the view was a child of `UIManager`, so `[ElementQuery]`, `[ForPlatforms]`, the injected style sheet and the "shown" callback never ran. Initialisation now runs for every view; only registration is skipped under the manager.
10. **`UIToolkitView` double "shown".** `ShowInstant` calls `NotifyShown` directly and `OnEnable` also schedules `AnimationCompleted` → `NotifyShown` (when initialised). Should instant show notify once?
11. **`UIToolkitView.Awake` is `protected` but not `virtual`** (unlike `UICanvasView`). Subclasses that declare `Awake` hide it. Intended?
12. **Unused fields.** `_isObjectAlive` in both view bases is never used. Safe to remove?
13. **`ViewShowButtonAttribute` accepts only exact `Button` fields** (`field.FieldType != typeof(Button)`), so a `CustomButton` field is rejected. Should subclasses of `Button` be allowed? It also only shows the target on the `Main` layer with default transitions; is a layer/popup option wanted?

## View extensions

(Item 14 is answered; see the Answered section at the end.)

15. **`[RequireComponent(typeof(IView))]`** on `ViewExtensionBase` uses an interface type; Unity normally needs a component type there. Does it have any effect?

## Selection and button modules

16. **Override fallback semantics.** For the Selected state, modules compute `_overriddenSelected?.GetValue(_defaultX) ?? _selectedX`. An override that exists but is disabled falls back to the **default** value, not to the serialized selected value. Intended?
17. **`CanvasGroupSelectionVisualModule.SetAlphaOverride`** builds `CanvasGroupData(value, true, true, false)`, forcing interactable / block raycasts on and ignore-parent off. Should it keep the serialized flags?
18. **Null module entries.** `CustomButton.InitializeIfNeeded` and several `SelectableElement` loops call module members without a null check; a missing/renamed `[SerializeReference]` type produces a null entry and a `NullReferenceException`. The inspector shows "Missing Type" but the runtime does not guard. Known?
19. **Leftovers from the MonoBehaviour era.** `[AddComponentMenu]` on `FontSelectionVisualModule` and `GameObjectToggleSelectionVisualModule`, and `component is MonoBehaviour mono && mono == null` checks. Remove?
20. **Animation settings hidden for some modules.** `FontVC`, `GameObjectToggleVC`, `FontSelectionVisualModule` and `GameObjectToggleSelectionVisualModule` drawers do not show `_animate` / `_duration`, yet those fields still drive the click delay. Since `_animate` defaults to false this is harmless, but is it intended?
21. **No drawers for `ScaleVC` / `ScaleSelectionVisualModule`.** They fall back to default rendering (no toggle+value rows). Planned?
22. **`SelectableElement` click delay** waits for the longest animation using real time even when a module uses scaled time. Intended?

## Premium state and core coupling

23. **What does `new AutomaticAdRequest(true).Invoke()` do on a premium click?** It is defined in `com.fixer33.core`; the reading here is "open the paywall / show an ad" (assumed).
24. **Compilation without optional core services.** `CustomButton`, `SelectableElement`, `RestoreBtn` reference `IAP` directly, and `UICanvasView<T>` references `AutomaticAdRequest`. If core compiles these types only under certain define symbols, UI Core would not compile without them. Are they always available in core?
    - **Answered (1.8.0):** UI Core now uses only core's SDK-free hooks (`PremiumStatus`, `AutomaticAdRequest`); `RestoreBtn` moved to `com.fixer33.platform-services`.

## Dependencies and packaging

25. **UniTask is not declared** in `package.json` though the runtime asmdef references `UniTask`. Should it be a declared dependency (it cannot be, as a Git package, without a scoped registry) or documented as a prerequisite?
26. **Zenject and TextMeshPro are not declared.** Zenject is assumed to come through `com.fixer33.core` → `com.fixer33.extenject-fork` (`https://github.com/Fixer33/ZenjectPackage.git`). Is relying on the transitive dependency intended?
27. **Declared `com.fixer33.core` version is 2.2.4.** Is that the minimum required, or should it track the latest core release?
28. **Sample dependencies** (DOTween, Unity Localization, UniTask, core purchasing/ads) are not stated anywhere except the "Some of them use DOTween" note in `package.json`. Should samples get an asmdef with `defineConstraints`/`versionDefines`, or a README?
29. **Sample namespace collision.** The Basic Canvas Views sample declares types in `UI.ViewBases`, the same namespace as the runtime `UICanvasView`. Intended for convenience?

## Samples

30. **`AnimatedView` needs animation events.** It completes transitions only via `AE_OnShown` / `AE_OnHidden`, but the clips embedded in `ScreenControllerBase.controller` contain no animation events. Are users expected to add them, or should the controller ship with them?
31. **`Paywall.OnValidate`** clamps `_defaultSubBtn` to `[0, _subBtns.Length]` (inclusive upper bound), which allows an out-of-range index. Typo for `Length - 1`?
32. **`InternetPopup`** loops forever with `async void` while `Application.isPlaying`, even after the object is destroyed. Acceptable for a sample?

## Documentation and history

33. **CHANGELOG drift.** 1.4.0 mentions `StandaloneAnimatedVC` and `StandaloneAnimatedSVM`, which do not exist in the code, and "Scriptable property overrides" (the code has runtime `Set*Override` methods). 1.6.0 and 1.5.0 are undated; an older `1.0.0` entry appears after `1.0.2`. Should the changelog be corrected?
34. **README claim "Standalone animation system ... supporting DOTween-independent logic"** refers to the coroutine lerp in `CustomButtonModule` / `SelectableElementModule` (assumed). Confirm wording.
35. **File/type name mismatch.** `Runtime/IMultipleScreenInstance.cs` declares `IMultipleViewInstance`. Rename the file?
36. **No tests.** Are tests planned for `UIManager` navigation or the module system?

## Answered

1. **Early `return` while hiding higher layers — was confirmed as intended, changed in 2.0.0.** In `ShowViewAsync(Type, ...)`, `_canBeShown` is set to `false`, then the loop over higher layers did `return` when a higher-layer view was alive but not visible, so the new view was not shown and `CanBeShown` stayed false. HellTower (local 1.5.0) hit this as a deadlock with popups that close themselves (invisible during their hide animation) and changed it to skip that view; 2.0.0 takes the HellTower fix. Re-confirm if the old behaviour was relied on anywhere.
2. **Back navigation stack — planned for the future, not now.** `PreviousMainView` holds a single view and `UICanvasView.BackToPreviousView` has a TODO to turn it into a stack. The author confirmed a stack is planned for a later version; the single slot stays for now. (Whether popups/other layers should take part is still open and will be decided when the stack is built.)
14. **View extensions are not found — fixed and verified in Unity.** A probe confirmed that `GetComponents<IViewExtension<IView>>()` finds a `ViewExtensionBase<IView>` subclass and that its `OnShowStart` runs. Views previously collected extensions with `GetComponents<IViewExtension>()`, but `ViewExtensionBase<TView>` and `ViewExtensionBase` implement only `IViewExtension<TView>`, so their callbacks were never invoked. Views now look up `IViewExtension<IView>`, which these classes match through the covariance of `IViewExtension<out TView>`.
