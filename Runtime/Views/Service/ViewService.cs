using System;
using System.Collections.Generic;
using System.Threading;
using Core.Content;
using Core.Layout;
using Core.States;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using Zenject;
using Object = UnityEngine.Object;

namespace UI
{
    /// <summary>
    /// Shows, hides and releases views for the global scope and the active game state (see <see cref="IViewService"/>).
    /// A plain class bound in the global container by <see cref="GlobalViewsModule"/>; it also presents the state
    /// machine's transition and entry views (<see cref="IStateTransitionPresenter"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>Scopes.</b> The global registry is made from <see cref="ViewServiceSettings.GlobalViews"/>; each
    /// entered state gets one from its <see cref="StateViewsModule"/>. Lookups go state first, then global. Leaving a
    /// state hides its views, destroys their instances and releases their prefabs.</para>
    /// <para><b>Instances.</b> A view is loaded through its scope's <see cref="ContentScope"/>, instantiated with
    /// <c>InstantiateAsync</c> under an inactive staging object, injected from its scope's container, then moved under
    /// the plain <c>UI</c> root (no Canvas, so every view canvas stays a root canvas) and hidden.</para>
    /// <para><b>Layers.</b> Sorting order comes from <see cref="UILayerSettings"/>. Each layer has one current view, a
    /// back-stack and a queue of requests; different layers don't block each other.</para>
    /// <para>Transition views must be global views (the old state's views are gone before the transition ends).</para>
    /// <para><b>Layout changes.</b> When <see cref="IScreenLayoutService.LayoutChanged"/> picks another variant for an
    /// instantiated view, a visible view is rebuilt in place (see <see cref="ViewRebuilt"/>), a hidden one is destroyed
    /// (and, for a <see cref="ViewLoadPolicy.Preload"/> entry, re-created hidden right away) and pooled instances of
    /// the old variant are dropped. Rebuilds run in the layer's queue.</para>
    /// </remarks>
    public sealed class ViewService : IViewService, IStateTransitionPresenter, IInitializable, IDisposable
    {
        internal const string LOG_PREFIX = "[Views] ";
        public const string GlobalOwner = "Global";
        public const string LegacyOwner = "Legacy";

        private readonly ViewServiceSettings _settings;
        private readonly DiContainer _globalContainer;
        private UILayerSettings _layers;
        private bool _ownsLayers;
        private ViewRegistry _legacy;
        private ContentScope _legacyContent;
        private readonly IScreenLayoutService _layout;
        private readonly IViewInstantiator _instantiator;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly List<ViewRegistry> _registries = new();
        private readonly Dictionary<GameStateContext, ViewRegistry> _stateRegistries = new();
        private readonly Dictionary<string, LayerState> _layerStates = new();
        private readonly Dictionary<IView, ViewSlot> _slotsByView = new();
        private readonly HashSet<string> _unknownLayersLogged = new();

        private Transform _root;
        private Transform _staging;
        private ViewSlot _transitionSlot;
        private float _transitionProgress;
        private bool _rebuildRequested;
        private bool _rebuilding;
        private bool _disposed;

        /// <param name="globalContainer">Container global views are injected from (where the service is bound).</param>
        /// <param name="settings">Layers and global views.</param>
        /// <param name="globalContent">Loads global views' prefabs.</param>
        /// <param name="layout">Picks variants. Optional: the current screen when missing.</param>
        /// <param name="instantiator">Optional: <see cref="AsyncViewInstantiator"/> when missing.</param>
        [Inject]
        public ViewService(DiContainer globalContainer, ViewServiceSettings settings,
            [Inject(Id = ContentScope.GlobalId)] ContentScope globalContent,
            [InjectOptional] IScreenLayoutService layout = null,
            [InjectOptional] IViewInstantiator instantiator = null)
        {
            if (globalContainer == null)
                throw new ArgumentNullException(nameof(globalContainer));
            if (globalContent == null)
                throw new ArgumentNullException(nameof(globalContent));

            _globalContainer = globalContainer;
            _settings = settings ?? new ViewServiceSettings(null);
            _layers = _settings.Layers;
            if (_layers == null)
            {
                Debug.LogWarning(LOG_PREFIX + "No UI Layers asset is set; only Default and Popup exist. Assign one " +
                                 "on the Global Views module of the game states config.");
                _layers = UILayerSettings.CreateDefault();
                _ownsLayers = true;
            }

            _layers.Changed += ReapplySorting;
            _layout = layout;
            if (_layout != null)
                _layout.LayoutChanged += OnLayoutChanged;
            _instantiator = instantiator ?? AsyncViewInstantiator.Instance;

            Global = new ViewRegistry(GlobalOwner, globalContainer, globalContent, null, _settings.GlobalViews,
                _lifetime.Token);
            _registries.Add(Global);
        }

        public event Action<IView, bool> VisibilityChanged;
        public event Action<IView, IView> ViewRebuilt;

        /// <summary>The global scope's views.</summary>
        public ViewRegistry Global { get; }
        public UILayerSettings Layers => _layers;
        /// <summary>The layout variants are picked for.</summary>
        public ScreenLayout CurrentLayout => _layout?.Current ?? ScreenLayout.FromScreen();
        /// <summary>True while views are being rebuilt for a layout change.</summary>
        public bool IsRebuilding => _rebuilding;

        /// <summary>The plain root every view is parented under (created on first use).</summary>
        public Transform Root
        {
            get
            {
                if (_root == null)
                    CreateRoot();
                return _root;
            }
        }

        /// <summary>The active state's registry, or null.</summary>
        public ViewRegistry ActiveState
        {
            get
            {
                for (int i = _registries.Count - 1; i > 0; i--)
                {
                    if (_registries[i].State != null)
                        return _registries[i];
                }

                return null;
            }
        }

        /// <summary>The legacy scope (views of <c>UIInstaller</c> / <c>UIManager</c>, direct prefab references and views
        /// placed in scenes), or null while no legacy code used the service.</summary>
        public ViewRegistry Legacy => _legacy;

        /// <summary>Starts preloading the global views marked <see cref="ViewLoadPolicy.Preload"/>.</summary>
        public void Initialize() => PreloadGlobalAsync().Forget();

        #region IViewService

        public async UniTask<T> Show<T>(IViewData data = null, ShowOptions options = default,
            CancellationToken ct = default) where T : IView => (T)await Show(typeof(T), data, options, ct);

        public async UniTask<IView> Show(Type viewType, IViewData data = null, ShowOptions options = default,
            CancellationToken ct = default)
        {
            ThrowIfDisposed();
            var slot = FindSlot(viewType, options.InstanceId, true, false);
            if (slot == null)
                throw NotRegistered(viewType, options.InstanceId);

            return await ShowSlot(slot, data, options, ct);
        }

        public UniTask Hide<T>(bool instant = false, int? instanceId = null) where T : IView =>
            Hide(typeof(T), instant, instanceId);

        public UniTask Hide(Type viewType, bool instant = false, int? instanceId = null)
        {
            if (_disposed)
                return UniTask.CompletedTask;

            var slot = FindSlot(viewType, instanceId, false, false);
            return slot == null ? UniTask.CompletedTask : HideSlot(slot, instant);
        }

        public UniTask Hide(IView view, bool instant = false)
        {
            if (_disposed || view == null || _slotsByView.TryGetValue(view, out var slot) == false)
                return UniTask.CompletedTask;

            return HideSlot(slot, instant);
        }

        public UniTask<bool> Back(ViewLayer layer = default, bool instant = false)
        {
            if (_disposed)
                return UniTask.FromResult(false);

            var state = GetLayerState(layer);
            return state.Run(() => BackLocked(state, instant), CancellationToken.None);
        }

        public bool TryGet<T>(out T view, int? instanceId = null) where T : IView
        {
            if (TryGet(typeof(T), out var found, instanceId) && found is T typed)
            {
                view = typed;
                return true;
            }

            view = default;
            return false;
        }

        public bool TryGet(Type viewType, out IView view, int? instanceId = null)
        {
            var slot = _disposed ? null : FindSlot(viewType, instanceId, false, false);
            view = slot != null && slot.HasInstance ? slot.View : null;
            return view != null;
        }

        public UniTask Warm<T>(int? instanceId = null, CancellationToken ct = default) where T : IView =>
            Warm(typeof(T), instanceId, ct);

        public async UniTask Warm(Type viewType, int? instanceId = null, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            var slot = FindSlot(viewType, instanceId, true, false);
            if (slot == null)
                throw NotRegistered(viewType, instanceId);

            await EnsureInstanceAsync(slot, ct);
        }

        public bool IsRegistered(Type viewType, int? instanceId = null) =>
            _disposed == false && Resolve(viewType, instanceId, false, out _, out _, out _, out _);

        public IView GetCurrent(ViewLayer layer)
        {
            var slot = _layerStates.TryGetValue(NormalizeLayer(layer).Id, out var state) ? state.Current : null;
            return slot != null && slot.HasInstance ? slot.View : null;
        }

        public bool TryGetLayer(IView view, out ViewLayer layer)
        {
            if (view != null && _slotsByView.TryGetValue(view, out var slot))
            {
                layer = slot.Layer;
                return true;
            }

            layer = default;
            return false;
        }

        #endregion

        #region Scopes

        /// <summary>Creates the registry of an entering state. Called by <see cref="StateViewsModule"/>; a state has at
        /// most one. Its views are released by <see cref="DetachState"/>.</summary>
        public ViewRegistry AttachState(GameStateContext state, IReadOnlyList<ViewEntry> entries)
        {
            ThrowIfDisposed();
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (_stateRegistries.ContainsKey(state))
                throw new InvalidOperationException($"State '{state.Id}' already has a view registry (more than one views module?).");

            var registry = new ViewRegistry(state.Id, state.Container, state.Content, state, entries, state.Lifetime);
            _stateRegistries.Add(state, registry);
            _registries.Add(registry);
            return registry;
        }

        private static bool HasVariantForPlatform(ViewEntry entry, Core.Utilities.PlatformSpecification platform)
        {
            foreach (var variant in entry.Variants)
            {
                if (variant != null && variant.MatchesPlatform(platform))
                    return true;
            }

            return false;
        }

        /// <summary>The registry of <paramref name="state"/>, or null.</summary>
        public ViewRegistry GetRegistry(GameStateContext state) =>
            state != null && _stateRegistries.TryGetValue(state, out var registry) ? registry : null;

        /// <summary>Loads and instantiates (hidden) every <see cref="ViewLoadPolicy.Preload"/> entry of a registry, in
        /// parallel. An entry with no variant for the current platform is skipped: the view doesn't exist on this
        /// platform (its prefabs are left out of the build by <c>ViewVariantPlatformFilter</c>), and showing it throws.
        /// </summary>
        public async UniTask PreloadAsync(ViewRegistry registry, IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            ThrowIfDisposed();
            var slots = new List<ViewSlot>();
            var platform = CurrentLayout.Platform;
            foreach (var entry in registry.Entries)
            {
                if (entry.Load != ViewLoadPolicy.Preload || entry.AnyInstanceId && entry.IsMultiInstance)
                    continue;
                if (HasVariantForPlatform(entry, platform) == false)
                {
                    Debug.Log(LOG_PREFIX + $"{registry.Owner}: {entry} has no variant for {platform}; not preloaded.");
                    continue;
                }

                var id = entry.IsMultiInstance ? entry.InstanceId : 0;
                slots.Add(registry.GetSlot(entry, entry.ViewType, id, NormalizeLayer(entry.Layer), true));
            }

            if (slots.Count == 0)
            {
                progress?.Report(1f);
                return;
            }

            var done = 0;
            var tasks = new UniTask[slots.Count];
            for (int i = 0; i < slots.Count; i++)
                tasks[i] = PreloadOne(slots[i]);

            await UniTask.WhenAll(tasks);

            async UniTask PreloadOne(ViewSlot slot)
            {
                await EnsureInstanceAsync(slot, ct);
                progress?.Report(++done / (float)slots.Count);
            }
        }

        /// <summary>Preloads the global <see cref="ViewLoadPolicy.Preload"/> views (also started by
        /// <see cref="Initialize"/>; calling it again waits for the same work).</summary>
        public UniTask PreloadGlobalAsync() => PreloadAsync(Global, null, _lifetime.Token);

        /// <summary>Hides every shown view of a registry (instantly by default). Called when its state starts exiting.</summary>
        public async UniTask HideAllAsync(ViewRegistry registry, bool instant = true)
        {
            if (registry == null || _disposed)
                return;

            var tasks = new List<UniTask>();
            foreach (var slot in registry.Slots)
            {
                if (slot.HasInstance && (slot.Shown || slot.View.IsVisible()))
                    tasks.Add(HideSlot(slot, instant));
            }

            await UniTask.WhenAll(tasks);
        }

        /// <summary>Destroys every instance of a state's registry, drops its views from the layers and back-stacks and
        /// releases their prefabs. Called by <see cref="StateViewsModule"/> after the state's controllers are disposed.</summary>
        public void DetachState(GameStateContext state)
        {
            if (state == null || _stateRegistries.Remove(state, out var registry) == false)
                return;

            _registries.Remove(registry);
            ReleaseRegistry(registry);
        }

        /// <summary>Every instantiated view (pooled ones excluded), global first. Fills <paramref name="into"/> when
        /// given, to avoid allocating.</summary>
        public List<ViewInstanceInfo> GetInstances(List<ViewInstanceInfo> into = null)
        {
            into ??= new List<ViewInstanceInfo>();
            into.Clear();
            foreach (var registry in _registries)
            {
                foreach (var slot in registry.Slots)
                {
                    if (slot.HasInstance)
                        into.Add(new ViewInstanceInfo(slot.View, slot.Entry, slot.InstanceId, slot.VariantIndex,
                            registry, slot.Layer, slot.Shown));
                }
            }

            return into;
        }

        #endregion

        #region Legacy scope

        /// <summary>
        /// Creates the legacy scope: a global-like registry whose prefabs are direct references (loaded through
        /// <see cref="DirectContentBackend"/>), used by <c>UIInstaller</c> and <c>UIManager</c>. Lookups find it after
        /// the active state and before the global scope. Views are injected from <paramref name="container"/>. A
        /// service has at most one; calling it again adds the entries to it.
        /// </summary>
        public ViewRegistry AttachLegacy(IReadOnlyList<ViewEntry> entries, DiContainer container = null)
        {
            ThrowIfDisposed();
            if (_legacy != null)
            {
                Debug.LogWarning(LOG_PREFIX + "The legacy scope already exists; a second UIInstaller was ignored.");
                return _legacy;
            }

            EnsureLegacyLayers();
            _legacyContent = new ContentScope(LegacyOwner, DirectContentBackend.Instance);
            _legacy = new ViewRegistry(LegacyOwner, container ?? _globalContainer, _legacyContent, null, entries,
                _lifetime.Token) { IsLegacy = true, Instantiator = SynchronousViewInstantiator.Instance };
            _registries.Insert(1, _legacy);
            return _legacy;
        }

        /// <summary>Makes sure the layers contain what legacy code uses: <c>Custom1</c> and <c>Custom2</c> between
        /// Default and Popup, <c>Custom3</c> and <c>Custom4</c> after Popup (the order of the old <c>UILayer</c>
        /// enum). When the layers asset lacks them, the service continues with a runtime copy that has them; the asset
        /// itself is not changed.</summary>
        public void EnsureLegacyLayers()
        {
            if (_layers.HasLegacyLayers)
                return;

            var copy = _layers.CreateWithLegacyLayers();
            _layers.Changed -= ReapplySorting;
            if (_ownsLayers)
                DestroyObject(_layers);
            _layers = copy;
            _ownsLayers = true;
            _layers.Changed += ReapplySorting;
            ReapplySorting();
        }

        /// <summary>Registers a view that exists already (placed in a scene) with the legacy scope, so the service can
        /// show and hide it. The service never destroys it. This is what the old <c>UIManager.RegisterView</c> does.</summary>
        /// <returns>False when a view of the same type (and instance id) is already registered.</returns>
        public bool RegisterExternal(IView view, ViewLayer layer = default)
        {
            ThrowIfDisposed();
            if (view == null)
                throw new ArgumentNullException(nameof(view));

            if (_legacy == null)
            {
                EnsureLegacyLayers();
                _legacyContent = new ContentScope(LegacyOwner, DirectContentBackend.Instance);
                _legacy = new ViewRegistry(LegacyOwner, _globalContainer, _legacyContent, null, null, _lifetime.Token)
                    { IsLegacy = true };
                _registries.Insert(1, _legacy);
            }

            if (_slotsByView.ContainsKey(view))
                return false;

            var id = view is IMultipleViewInstance multiple ? multiple.GetMultipleViewId() : 0;
            var slot = _legacy.AddExternal(view, NormalizeLayer(layer), id);
            if (slot == null)
                return false;

            // No canvas: a scene view keeps its own sorting order
            slot.SetInstance(view.GameObject, view, null, -1, null, 0);
            slot.Shown = view.IsVisible();
            _slotsByView[view] = slot;
            view.VisibilityChanged += OnViewVisibilityChanged;
            return true;
        }

        /// <summary>Removes a view registered with <see cref="RegisterExternal"/>.</summary>
        /// <returns>False when the view is not registered that way.</returns>
        public bool UnregisterExternal(IView view)
        {
            if (_disposed || view == null || _slotsByView.TryGetValue(view, out var slot) == false || slot.IsExternal == false)
                return false;

            ReleaseInstance(slot, false);
            slot.Registry.RemoveExternal(slot);
            return true;
        }

        #endregion

        #region IStateTransitionPresenter

        public async UniTask ShowTransitionAsync(StateTransition transition, CancellationToken ct)
        {
            var viewType = transition.TransitionView;
            if (viewType == null || _disposed)
                return;

            var slot = FindSlot(viewType, null, true, true);
            if (slot == null)
                throw new InvalidOperationException(
                    $"Transition view {viewType.Name} is not a global view. Add it to the Global Views module of the game states config.");

            if (_transitionSlot != null && _transitionSlot != slot)
                await HideTransitionSlot();

            slot.IsTransitionView = true;
            _transitionSlot = slot;
            _transitionProgress = 0f;
            await ShowSlot(slot, new StateTransitionViewData(transition), new ShowOptions { SkipBackStack = true }, ct,
                view => (view as ITransitionProgressView)?.SetProgress(0f));
        }

        public void ReportProgress(StateTransition transition, float progress)
        {
            _transitionProgress = progress;
            if (_transitionSlot is { HasInstance: true } && _transitionSlot.View is ITransitionProgressView view)
                view.SetProgress(progress);
        }

        public async UniTask ShowEntryViewAsync(GameStateContext state, Type entryView, CancellationToken ct) =>
            await Show(entryView, null, default, ct);

        public UniTask HideTransitionAsync(StateTransition transition) => HideTransitionSlot();

        private async UniTask HideTransitionSlot()
        {
            var slot = _transitionSlot;
            if (slot == null)
                return;

            _transitionSlot = null;
            slot.IsTransitionView = false;
            await HideSlot(slot, false);
        }

        #endregion

        #region Show and hide

        private UniTask<IView> ShowSlot(ViewSlot slot, IViewData data, ShowOptions options, CancellationToken ct,
            Action<IView> beforeShow = null)
        {
            if (options.Layer.HasValue)
                MoveToLayer(slot, NormalizeLayer(options.Layer.Value));
            var layer = GetLayerState(slot.Layer);
            return layer.Run(() => ShowLocked(layer, slot, data, options, ct, beforeShow), ct);
        }

        /// <summary>A view shown on another layer than its slot's leaves the old layer (and its back-stack).</summary>
        private void MoveToLayer(ViewSlot slot, ViewLayer layer)
        {
            if (slot.Layer == layer)
                return;

            if (_layerStates.TryGetValue(slot.Layer.Id, out var old))
            {
                if (old.Current == slot)
                    old.Current = null;
                old.RemoveFromBackStack(slot);
            }

            slot.Layer = layer;
        }

        /// <summary>Runs inside the layer's queue.</summary>
        private async UniTask<IView> ShowLocked(LayerState layer, ViewSlot slot, IViewData data, ShowOptions options,
            CancellationToken ct, Action<IView> beforeShow)
        {
            var view = await EnsureInstanceAsync(slot, ct);
            ct.ThrowIfCancellationRequested();
            if (slot.Registry.IsReleased)
                throw new OperationCanceledException($"{slot.Registry.Owner} was released while showing {slot}.");

            if (data != null)
                slot.LastData = data;

            if (layer.Current == slot && slot.Shown && view.IsVisible())
            {
                // Already shown: only take the new data
                if (data != null && view is IBindableView shownBindable)
                    shownBindable.Bind(data);
                return view;
            }

            if (slot.IsTransitionView == false && HidesLayersAbove(slot.Layer))
                HideLayersAbove(slot.Layer, options.Instant);

            var current = layer.Current;
            if (current != null && current != slot)
            {
                layer.Current = null;
                if (options.SkipBackStack == false && current.IsTransitionView == false && current.Registry.IsReleased == false)
                {
                    layer.RemoveFromBackStack(current);
                    layer.BackStack.Add((current, current.LastData));
                }

                await HideAndRelease(current, options.Instant);
            }

            layer.RemoveFromBackStack(slot);
            layer.Current = slot;
            ApplySorting(slot);

            if (data != null && view is IBindableView bindable)
                bindable.Bind(data);
            beforeShow?.Invoke(view);

            slot.Shown = true;
            if (options.Instant)
            {
                view.ShowInstant(data);
            }
            else
            {
                var shown = new UniTaskCompletionSource();
                view.Show(() => shown.TrySetResult(), null, data);
                await shown.Task;
            }

            return view;
        }

        private UniTask HideSlot(ViewSlot slot, bool instant)
        {
            var layer = GetLayerState(slot.Layer);
            return layer.Run(async () =>
            {
                if (layer.Current == slot)
                    layer.Current = null;
                await HideAndRelease(slot, instant);
                return true;
            }, CancellationToken.None);
        }

        private async UniTask<bool> BackLocked(LayerState layer, bool instant)
        {
            while (layer.BackStack.Count > 0)
            {
                var (previous, data) = layer.BackStack[layer.BackStack.Count - 1];
                layer.BackStack.RemoveAt(layer.BackStack.Count - 1);
                if (previous.Registry.IsReleased || _registries.Contains(previous.Registry) == false)
                    continue;

                await ShowLocked(layer, previous, data, new ShowOptions { Instant = instant, SkipBackStack = true },
                    CancellationToken.None, null);
                return true;
            }

            return false;
        }

        /// <summary>Hides a slot's view (inside its layer's queue) and, for <see cref="ViewKeepPolicy.DestroyOnHide"/>,
        /// releases the instance.</summary>
        private async UniTask HideAndRelease(ViewSlot slot, bool instant)
        {
            if (slot.HasInstance == false)
            {
                slot.Shown = false;
                return;
            }

            var view = slot.View;
            if (IView.IsAlive(view) && (slot.Shown || view.IsVisible()))
            {
                slot.HidingByService = true;
                try
                {
                    // An animated hide of a view that isn't fully visible may never call back; hide those instantly
                    if (instant || view.IsVisible() == false)
                    {
                        view.HideInstant();
                    }
                    else
                    {
                        var hidden = new UniTaskCompletionSource();
                        view.Hide(() => hidden.TrySetResult());
                        await hidden.Task;
                    }
                }
                finally
                {
                    slot.HidingByService = false;
                    slot.Shown = false;
                }
            }

            slot.Shown = false;
            if (slot.Entry.Keep == ViewKeepPolicy.DestroyOnHide && slot.IsTransitionView == false)
                ReleaseInstance(slot, true);
        }

        private void HideLayersAbove(ViewLayer layer, bool instant)
        {
            var index = _layers.IndexOf(layer);
            foreach (var state in _layerStates.Values)
            {
                if (state.Current == null || _layers.IndexOf(state.Layer) <= index)
                    continue;

                var above = state;
                above.Run(async () =>
                {
                    var current = above.Current;
                    if (current == null || current.IsTransitionView)
                        return false;

                    above.Current = null;
                    await HideAndRelease(current, instant);
                    return true;
                }, CancellationToken.None).Forget();
            }
        }

        private bool HidesLayersAbove(ViewLayer layer) =>
            _layers.TryGet(layer, out var definition) && definition.HidesLayersAbove;

        #endregion

        #region Instances

        private async UniTask<IView> EnsureInstanceAsync(ViewSlot slot, CancellationToken ct)
        {
            if (slot.HasInstance)
                return slot.View;

            if (slot.Registry.IsReleased)
                throw new OperationCanceledException($"{slot.Registry.Owner} was released.");

            // Creation may finish synchronously (and clear slot.Creating), so keep the source in a local
            var creating = slot.Creating;
            if (creating == null)
            {
                creating = new UniTaskCompletionSource<IView>();
                slot.Creating = creating;
                CreateInstance(slot, creating).Forget();
            }

            return ct.CanBeCanceled ? await creating.Task.AttachExternalCancellation(ct) : await creating.Task;
        }

        private async UniTaskVoid CreateInstance(ViewSlot slot, UniTaskCompletionSource<IView> completion)
        {
            try
            {
                var view = await CreateInstanceCore(slot);
                if (slot.Creating == completion)
                    slot.Creating = null;
                completion.TrySetResult(view);
            }
            catch (Exception e)
            {
                if (slot.Creating == completion)
                    slot.Creating = null;
                completion.TrySetException(e);
            }
        }

        private async UniTask<IView> CreateInstanceCore(ViewSlot slot)
        {
            var registry = slot.Registry;
            var entry = slot.Entry;
            var layout = CurrentLayout;

            if (entry.AnyInstanceId)
            {
                while (registry.TryTakePooled(entry, out var pooled))
                {
                    // A pooled instance made for another layout is not reused
                    if (pooled.VariantIndex != ViewVariantSelector.Select(entry, layout))
                    {
                        DestroyBuilt(registry, pooled);
                        continue;
                    }

                    pooled.Instance.name = InstanceName(slot, pooled.Prefab);
                    if (pooled.View is IMultipleViewInstance pooledMultiple)
                        pooledMultiple.SetMultipleViewId(slot.InstanceId);
                    Adopt(slot, pooled);
                    return pooled.View;
                }
            }

            var variantIndex = ViewVariantSelector.Select(entry, layout);
            var built = await BuildAsync(slot, variantIndex, registry.Lifetime);
            Adopt(slot, built);

            // The layout changed while loading; a rebuild pass may have run before this instance existed
            if (variantIndex != ViewVariantSelector.Select(entry, CurrentLayout))
                RequestRebuild();
            return built.View;
        }

        /// <summary>Loads a variant's prefab and instantiates it under the inactive staging object, injected and
        /// named but not activated (no Awake yet). On failure nothing is left behind.</summary>
        private async UniTask<PooledView> BuildAsync(ViewSlot slot, int variantIndex, CancellationToken ct)
        {
            var registry = slot.Registry;
            var entry = slot.Entry;
            if (variantIndex < 0)
                throw new InvalidOperationException($"{registry.Owner}: {entry} has no variants.");

            var variant = entry.Variants[variantIndex];
            if (variant == null || variant.HasPrefab == false)
                throw new InvalidOperationException($"{registry.Owner}: variant {variantIndex} of {entry} has no prefab.");

            var prefab = await registry.Content.LoadAsync<GameObject>(variant.ContentKey, null, ct);
            GameObject instance = null;
            try
            {
                instance = await (registry.Instantiator ?? _instantiator).InstantiateAsync(prefab, Staging, ct);
                if (registry.IsReleased || _disposed)
                    throw new OperationCanceledException($"{registry.Owner} was released while creating {slot}.");

                var view = instance.GetComponent<IView>();
                if (view == null)
                    throw new InvalidOperationException($"Prefab '{prefab.name}' of {entry} has no IView component on its root.");
                if (slot.ViewType.IsInstanceOfType(view) == false)
                    throw new InvalidOperationException(
                        $"Prefab '{prefab.name}' of {entry} has a {view.GetType().Name}, not a {slot.ViewType.Name}.");

                // Inject while still under the inactive staging object, so [Inject] runs before Awake
                registry.Container.InjectGameObject(instance);
                if (entry.IsMultiInstance && view is IMultipleViewInstance multiple)
                    multiple.SetMultipleViewId(slot.InstanceId);

                instance.name = InstanceName(slot, prefab);
                var prefabCanvas = prefab.GetComponent<Canvas>();
                return new PooledView(instance, view, prefab, variantIndex, instance.GetComponent<Canvas>(),
                    prefabCanvas != null ? prefabCanvas.sortingOrder : 0);
            }
            catch
            {
                if (instance != null)
                    _instantiator.Destroy(instance);
                registry.Content.Release(prefab);
                throw;
            }
        }

        /// <summary>Moves a built instance under its scope's group (this runs Awake), sorts it and hides it. It is not
        /// the slot's instance yet.</summary>
        private void Activate(ViewRegistry registry, ViewLayer layer, PooledView built)
        {
            built.Instance.transform.SetParent(GetGroup(registry), false); // activates it: Awake runs here
            // Legacy views keep the sorting order of their prefab, as they always did (layers only hid views then)
            if (built.Canvas != null && registry.IsLegacy == false)
                built.Canvas.sortingOrder = _layers.GetSortingOrder(layer, built.OrderInLayer);
            built.View.HideInstant();
        }

        /// <summary>Makes an activated instance the slot's instance and starts following its visibility.</summary>
        private void Attach(ViewSlot slot, PooledView built)
        {
            slot.SetInstance(built.Instance, built.View, built.Prefab, built.VariantIndex, built.Canvas, built.OrderInLayer);
            _slotsByView[built.View] = slot;
            built.View.VisibilityChanged += OnViewVisibilityChanged;
        }

        private void Adopt(ViewSlot slot, PooledView built)
        {
            Activate(slot.Registry, slot.Layer, built);
            Attach(slot, built);
            slot.Shown = false;
        }

        /// <summary>Destroys an instance that is not (or no longer) a slot's, and releases its prefab load.</summary>
        private void DestroyBuilt(ViewRegistry registry, PooledView built)
        {
            if (built.Instance != null)
                _instantiator.Destroy(built.Instance);
            if (built.Prefab != null)
                registry.Content.Release(built.Prefab);
        }

        /// <summary>Destroys (or pools) a slot's instance and releases its prefab. The slot stays and can create a
        /// new instance later.</summary>
        private void ReleaseInstance(ViewSlot slot, bool allowPool)
        {
            if (slot.Instance == null && slot.View == null)
                return;

            var view = slot.View;
            if (view != null)
            {
                view.VisibilityChanged -= OnViewVisibilityChanged;
                _slotsByView.Remove(view);
            }

            if (_layerStates.TryGetValue(slot.Layer.Id, out var layer) && layer.Current == slot)
                layer.Current = null;

            if (slot.IsExternal)
            {
                // Placed in a scene by someone else: forget it, never destroy it
                slot.ClearInstance();
                return;
            }

            if (allowPool && slot.Instance != null && slot.Registry.TryPool(slot.Entry, slot.ToPooled()))
            {
                slot.ClearInstance();
                return;
            }

            if (slot.Instance != null)
                _instantiator.Destroy(slot.Instance);
            if (slot.Prefab != null)
                slot.Registry.Content.Release(slot.Prefab);
            slot.ClearInstance();
        }

        private void ReleaseRegistry(ViewRegistry registry)
        {
            registry.BeginRelease();
            foreach (var layer in _layerStates.Values)
            {
                layer.RemoveFromBackStack(registry);
                if (layer.Current != null && layer.Current.Registry == registry)
                    layer.Current = null;
            }

            foreach (var slot in registry.Slots)
            {
                if (_transitionSlot == slot)
                    _transitionSlot = null;
                ReleaseInstance(slot, false);
            }

            foreach (var pooled in registry.DrainPools())
                DestroyBuilt(registry, pooled);

            registry.ClearSlots();
            if (registry.Group != null)
                DestroyObject(registry.Group.gameObject);
            registry.Group = null;
        }

        private void OnViewVisibilityChanged(object sender, ViewVisibilityArgs args)
        {
            if (sender is not IView view)
                return;

            if (args.IsVisible == false && _slotsByView.TryGetValue(view, out var slot) && slot.HidingByService == false)
            {
                // The view hid itself (e.g. its own close button)
                slot.Shown = false;
                if (_layerStates.TryGetValue(slot.Layer.Id, out var layer) && layer.Current == slot)
                    layer.Current = null;
                if (slot.Entry.Keep == ViewKeepPolicy.DestroyOnHide && slot.IsTransitionView == false)
                    ReleaseInstance(slot, true);
            }

            try
            {
                VisibilityChanged?.Invoke(view, args.IsVisible);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        #region Rebuild on layout change

        private void OnLayoutChanged(ScreenLayout old, ScreenLayout current) => RequestRebuild();

        /// <summary>Checks every instance's variant against the current layout. Requests that arrive during a pass are
        /// coalesced into one more pass after it.</summary>
        private void RequestRebuild()
        {
            if (_disposed)
                return;

            _rebuildRequested = true;
            if (_rebuilding == false)
                RunRebuildsAsync().Forget();
        }

        private async UniTaskVoid RunRebuildsAsync()
        {
            _rebuilding = true;
            try
            {
                while (_rebuildRequested && _disposed == false)
                {
                    _rebuildRequested = false;
                    await RebuildPassAsync();
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                _rebuilding = false;
            }
        }

        private async UniTask RebuildPassAsync()
        {
            var layout = CurrentLayout;
            List<ViewSlot> stale = null;
            List<PooledView> dropped = null;
            foreach (var registry in _registries.ToArray())
            {
                if (registry.IsReleased)
                    continue;

                if (registry.RemoveStalePooled(layout, ref dropped))
                {
                    foreach (var pooled in dropped)
                        DestroyBuilt(registry, pooled);
                    dropped.Clear();
                }

                foreach (var slot in registry.Slots)
                {
                    if (slot.HasInstance && VariantChanged(slot, layout))
                        (stale ??= new List<ViewSlot>()).Add(slot);
                }
            }

            if (stale == null)
                return;

            // Each rebuild waits for the layer's in-flight requests and holds the layer until its swap is done
            var tasks = new UniTask<bool>[stale.Count];
            for (int i = 0; i < stale.Count; i++)
            {
                var slot = stale[i];
                tasks[i] = GetLayerState(slot.Layer).Run(() => RebuildLocked(slot), CancellationToken.None);
            }

            await UniTask.WhenAll(tasks);
        }

        private static bool VariantChanged(ViewSlot slot, ScreenLayout layout)
        {
            var target = ViewVariantSelector.Select(slot.Entry, layout);
            return target >= 0 && target != slot.VariantIndex;
        }

        /// <summary>
        /// Runs inside the slot's layer queue. Hidden: the instance is destroyed and released. Visible: a new instance
        /// of the selected variant is built, bound and restored while the old one stays shown, then the two are
        /// swapped in one frame. The slot (layer's current view, back-stack entries, sorting) stays the same object.
        /// </summary>
        private async UniTask<bool> RebuildLocked(ViewSlot slot)
        {
            var registry = slot.Registry;
            if (_disposed || registry.IsReleased || slot.HasInstance == false || VariantChanged(slot, CurrentLayout) == false)
                return false;

            if (IsShown(slot) == false)
            {
                // Hidden: the next Show creates the right variant. Preload views are re-created right away.
                ReleaseInstance(slot, false);
                await RecreatePreloadedAsync(slot);
                return true;
            }

            var oldView = slot.View;
            var target = ViewVariantSelector.Select(slot.Entry, CurrentLayout);
            var capturable = oldView as ICapturableViewState;
            object state = null;
            if (capturable != null)
            {
                try
                {
                    state = capturable.Capture();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }

            PooledView built;
            try
            {
                built = await BuildAsync(slot, target, registry.Lifetime);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError(LOG_PREFIX + $"Rebuilding {slot} for the new layout failed; the old variant stays.");
                Debug.LogException(e);
                return false;
            }

            // The scope was released, the instance went away, or the layout moved on while loading
            if (_disposed || registry.IsReleased || slot.View != oldView || IView.IsAlive(oldView) == false ||
                ViewVariantSelector.Select(slot.Entry, CurrentLayout) != target)
            {
                DestroyBuilt(registry, built);
                return false;
            }

            if (IsShown(slot) == false)
            {
                // It hid itself while the new variant was loading
                DestroyBuilt(registry, built);
                ReleaseInstance(slot, false);
                await RecreatePreloadedAsync(slot);
                return true;
            }

            var newView = built.View;
            Activate(registry, slot.Layer, built);
            try
            {
                if (slot.LastData != null && newView is IBindableView bindable)
                    bindable.Bind(slot.LastData);
                if (capturable != null && newView is ICapturableViewState restorable)
                    restorable.Restore(state);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            // Swap in one frame. The old instance is not hidden through IView, so nothing takes it for a close.
            oldView.VisibilityChanged -= OnViewVisibilityChanged;
            _slotsByView.Remove(oldView);
            var oldInstance = slot.Instance;
            var oldPrefab = slot.Prefab;
            slot.SetInstance(built.Instance, newView, built.Prefab, built.VariantIndex, built.Canvas, built.OrderInLayer);
            _slotsByView[newView] = slot;

            if (slot == _transitionSlot && newView is ITransitionProgressView progressView)
                progressView.SetProgress(_transitionProgress);

            var canvasView = newView as ViewBases.UICanvasView;
            if (canvasView != null)
                canvasView.IsShowingAfterRebuild = true;
            try
            {
                newView.ShowInstant(slot.LastData);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                if (canvasView != null)
                    canvasView.IsShowingAfterRebuild = false;
            }

            newView.VisibilityChanged += OnViewVisibilityChanged;
            slot.Shown = true;

            if (oldInstance != null)
            {
                oldInstance.SetActive(false);
                _instantiator.Destroy(oldInstance);
            }

            if (oldPrefab != null)
                registry.Content.Release(oldPrefab);

            try
            {
                ViewRebuilt?.Invoke(oldView, newView);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            return true;
        }

        private static bool IsShown(ViewSlot slot) =>
            slot.Shown || IView.IsAlive(slot.View) && slot.View.IsVisible();

        /// <summary>
        /// After a hidden instance was destroyed by a rebuild: a <see cref="ViewLoadPolicy.Preload"/> entry gets a new
        /// hidden instance of the current variant right away, as it had when its scope started. Views that register
        /// themselves when created (or show themselves) keep working across layout changes this way. The old instance
        /// is destroyed first, so its OnDestroy runs before the new one's Awake.
        /// </summary>
        private async UniTask RecreatePreloadedAsync(ViewSlot slot)
        {
            var entry = slot.Entry;
            if (entry.Load != ViewLoadPolicy.Preload || entry.AnyInstanceId && entry.IsMultiInstance || slot.IsExternal)
                return;
            if (_disposed || slot.Registry.IsReleased || slot.HasInstance)
                return;

            try
            {
                await EnsureInstanceAsync(slot, slot.Registry.Lifetime);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Debug.LogError(LOG_PREFIX + $"Re-creating {slot} for the new layout failed; the next Show creates it.");
                Debug.LogException(e);
            }
        }

        #endregion

        private void ApplySorting(ViewSlot slot)
        {
            if (slot.Canvas != null && slot.Registry.IsLegacy == false)
                slot.Canvas.sortingOrder = _layers.GetSortingOrder(slot.Layer, slot.OrderInLayer);
        }

        private void ReapplySorting()
        {
            foreach (var registry in _registries)
            {
                foreach (var slot in registry.Slots)
                    ApplySorting(slot);
            }
        }

        private static string InstanceName(ViewSlot slot, GameObject source) =>
            slot.Entry.IsMultiInstance ? $"{source.name} [{slot.InstanceId}]" : source.name;

        #endregion

        #region Lookup

        private ViewSlot FindSlot(Type viewType, int? instanceId, bool create, bool globalOnly) =>
            Resolve(viewType, instanceId, globalOnly, out var registry, out var entry, out var concreteType, out var id)
                ? registry.GetSlot(entry, concreteType, id, NormalizeLayer(entry.Layer), create)
                : null;

        /// <summary>State first, then global: the first registry with an entry for the view wins, even when another
        /// registry already has an instance.</summary>
        private bool Resolve(Type viewType, int? instanceId, bool globalOnly, out ViewRegistry registry,
            out ViewEntry entry, out Type concreteType, out int id)
        {
            if (viewType != null)
            {
                for (int i = _registries.Count - 1; i >= 0; i--)
                {
                    registry = _registries[i];
                    if (globalOnly && registry != Global || registry.IsReleased)
                        continue;

                    if (registry.TryResolve(viewType, instanceId, out entry, out concreteType, out id))
                        return true;
                }
            }

            registry = null;
            entry = null;
            concreteType = null;
            id = 0;
            return false;
        }

        private Exception NotRegistered(Type viewType, int? instanceId)
        {
            var name = viewType?.Name ?? "(null)";
            if (instanceId.HasValue)
                name += $"[{instanceId.Value}]";
            var state = ActiveState?.Owner;
            return new InvalidOperationException(state != null
                ? $"View {name} is not registered in state '{state}' or in the global views."
                : $"View {name} is not registered in the global views (no state with views is active).");
        }

        private ViewLayer NormalizeLayer(ViewLayer layer)
        {
            if (_layers.IndexOf(layer) >= 0)
                return layer;

            if (_unknownLayersLogged.Add(layer.Id))
                Debug.LogWarning(LOG_PREFIX + $"UI layer '{layer.Name}' ({layer.Id}) is not in '{_layers.name}'; Default is used.");
            return ViewLayer.Default;
        }

        private LayerState GetLayerState(ViewLayer layer)
        {
            layer = NormalizeLayer(layer);
            if (_layerStates.TryGetValue(layer.Id, out var state) == false)
                _layerStates.Add(layer.Id, state = new LayerState(layer));
            return state;
        }

        #endregion

        #region Hierarchy

        private Transform Staging
        {
            get
            {
                if (_staging == null)
                    CreateRoot();
                return _staging;
            }
        }

        private void CreateRoot()
        {
            if (_root == null)
            {
                // A plain transform, no Canvas: every view canvas under it stays a root canvas
                var root = new GameObject(_settings.RootName);
                if (Application.isPlaying)
                    Object.DontDestroyOnLoad(root);
                _root = root.transform;
                root.AddComponent<ViewServiceRoot>();

                if (_settings.EventSystemPrefab != null && EventSystem.current == null &&
                    Object.FindAnyObjectByType<EventSystem>() == null)
                    Object.Instantiate(_settings.EventSystemPrefab, _root);
            }

            if (_staging == null)
            {
                var staging = new GameObject("[Loading views]");
                staging.SetActive(false);
                staging.transform.SetParent(_root, false);
                _staging = staging.transform;
            }
        }

        private Transform GetGroup(ViewRegistry registry)
        {
            if (registry.Group == null)
            {
                var group = new GameObject(registry.IsGlobal ? registry.Owner : $"State {registry.Owner}");
                group.transform.SetParent(Root, false);
                registry.Group = group.transform;
            }

            return registry.Group;
        }

        #endregion

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _layers.Changed -= ReapplySorting;
            if (_layout != null)
                _layout.LayoutChanged -= OnLayoutChanged;
            if (_lifetime.IsCancellationRequested == false)
                _lifetime.Cancel();

            for (int i = _registries.Count - 1; i >= 0; i--)
                ReleaseRegistry(_registries[i]);
            _registries.Clear();
            _stateRegistries.Clear();
            _layerStates.Clear();
            _slotsByView.Clear();
            _transitionSlot = null;
            VisibilityChanged = null;
            ViewRebuilt = null;

            if (_root != null)
                DestroyObject(_root.gameObject);
            _root = null;
            _staging = null;

            _legacy = null;
            _legacyContent?.Dispose();
            _legacyContent = null;

            if (_ownsLayers)
                DestroyObject(_layers);
        }

        private static void DestroyObject(Object asset)
        {
            if (asset == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(asset);
            else
                Object.DestroyImmediate(asset);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ViewService));
        }
    }
}
