#if UNITY_WEBGL
using UnifiedTask = Cysharp.Threading.Tasks.UniTask;
#else
using UnifiedTask = System.Threading.Tasks.Task;
#endif
using System;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;

#pragma warning disable CS0618 // The legacy API refers to itself

namespace UI
{
    public enum VisibilityChangeType
    {
        Regular,
        Instant
    }

    /// <summary>The fixed layers of the legacy <see cref="UIManager"/>. A view on a layer hides the views on every
    /// layer after it in this order. The new API uses <see cref="ViewLayer"/> (<see cref="ViewLayer.FromLegacy"/>
    /// maps one to the other).</summary>
    [Obsolete("UILayer is replaced by ViewLayer, a project-defined list of UI layers (Project Settings > Fixer33 > UI Layers). " +
              "Give each view entry its layer. See Documentation/Migration 1.x to 2.0.md in com.fixer33.ui-core.")]
    public enum UILayer
    {
        Main = 0,
        Custom1 = 1,
        Custom2 = 2,
        Popups = 3,
        Custom3 = 4,
        Custom4 = 5,
    }

    /// <summary>
    /// The legacy view manager, now a facade over <see cref="IViewService"/>: same public API and the same behaviour
    /// (layer hiding rules, callbacks, instant and regular show types, multi-instance ids), but the views are
    /// created, found and shown by the <see cref="ViewService"/>. Views of <c>UIInstaller</c> live in the service's
    /// legacy scope; views placed in scenes register themselves as before.
    /// </summary>
    /// <remarks>
    /// The manager shows one view per <see cref="UILayer"/> and hides the views on every layer above it, one show at
    /// a time (<see cref="CanBeShown"/>). New code uses <see cref="IViewService"/> (per layer queues, back-stack,
    /// states). See <c>Documentation/Migration 1.x to 2.0.md</c> for the mapping.
    /// </remarks>
    [Obsolete("UIManager is replaced by IViewService (inject it, or use game states with StateViewsModule). " +
              "See Documentation/Migration 1.x to 2.0.md in com.fixer33.ui-core.")]
    public class UIManager : MonoBehaviour
    {
        public static UIManager Instance { get; private set; }

        public event EventHandler<ViewVisibilityArgs> ViewVisibilityChanged;

        public IView PreviousMainView { get; private set; }
        private static Type _startViewType;
        public bool CanBeShown => _canBeShown;

        private ViewService _service;
        private bool _ownsService;
        private bool _serviceExpected;
        private bool _canBeShown = true;
        private StandaloneViewService _owned;

        /// <summary>The view service behind the manager. Created on first use when the manager was placed in a scene
        /// and no <c>UIInstaller</c> or <c>Create</c> gave it one.</summary>
        private ViewService Service
        {
            get
            {
                if (_service == null && _serviceExpected == false)
                {
                    _owned = LegacyUi.CreateStandaloneService();
                    Attach(_owned.Service, true);
                }

                return _service;
            }
        }

        protected virtual void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
            }
            else if (ReferenceEquals(Instance, this) == false)
            {
                Debug.LogError($"Second instance {gameObject.name} of class {nameof(UIManager)} was destroed");
                Destroy(gameObject);
                return;
            }

            if (Application.isPlaying)
                DontDestroyOnLoad(gameObject);
        }

        protected virtual void OnDestroy()
        {
            if (ReferenceEquals(Instance, this))
                Instance = null;

            if (_service != null)
                _service.VisibilityChanged -= OnServiceVisibilityChanged;

            if (_ownsService)
                _owned?.Dispose();
            _service = null;
        }

        private void Start()
        {
            // Views placed under the manager in a scene: hidden, except the start view; all registered
            var views = GetComponentsInChildren<IView>();
            if (views.Length == 0)
                return;

            var service = Service;
            if (service == null)
                return;

            foreach (var view in views)
            {
                var isStart = view.GetType() == _startViewType;
                if (isStart == false)
                    view.HideInstant();

                RegisterView(view);
                if (isStart)
                    service.Show(view.GetType(), null, ShowOptions.Instantly.OnLayer(ViewLayer.Default)).Forget();
            }
        }

        /// <summary>Connects the manager to its service. Called by <c>UIInstaller</c> and <see cref="Create"/>.</summary>
        internal void Attach(ViewService service, bool ownsService)
        {
            if (_service != null)
                _service.VisibilityChanged -= OnServiceVisibilityChanged;

            _service = service;
            _ownsService = ownsService;
            _serviceExpected = false;
            Instance = this;
            service.EnsureLegacyLayers();
            service.VisibilityChanged += OnServiceVisibilityChanged;
        }

        /// <summary>Tells the manager a service will be attached soon (the container is still installing), so it
        /// doesn't create its own.</summary>
        internal void ExpectService()
        {
            _serviceExpected = true;
            Instance = this;
        }

        internal void SetOwned(StandaloneViewService owned) => _owned = owned;

        internal void SetStartViewType(Type startViewType) => _startViewType = startViewType;

        /// <summary>True when the view type is one of the legacy scope's views.</summary>
        internal bool IsLegacyView(Type viewType) =>
            _service?.Legacy != null && viewType != null && _service.Legacy.FindEntry(viewType, null) != null;

        public void RegisterView(IView view)
        {
            var service = Service;
            if (service == null)
            {
                Debug.LogError($"Failed to register view {view.GameObject.name}: no view service is available.");
                return;
            }

            if (service.RegisterExternal(view))
                return;

            var type = view.GetType();
            if (view is IMultipleViewInstance multipleViewInstance)
            {
                int viewId = multipleViewInstance.GetMultipleViewId();
                service.TryGet(type, out var existing, viewId);
                Debug.LogError(
                    $"Failed to register view {view.GameObject.name}({type.Name}) as multiple view with id {viewId}!\n" +
                    $"Instance with such id already exists: {NameOf(existing)}");
                return;
            }

            service.TryGet(type, out var single);
            Debug.LogError($"Failed to register view {view.GameObject.name}({type.Name}) as regular!\n" +
                           $"Instance with such id already exists: {NameOf(single)}");
        }

        public void UnRegisterView(IView view)
        {
            var type = view.GetType();
            if (_service != null && _service.UnregisterExternal(view))
                return;

            if (view is IMultipleViewInstance)
                Debug.LogError($"Failed to unregister view {view.GameObject.name}({type.Name}). No instances registered");
            else
                Debug.LogError($"Failed to unregister view {view.GameObject.name}({type.Name}). No instance registered");
        }

        private void OnServiceVisibilityChanged(IView view, bool visible) =>
            ViewVisibilityChanged?.Invoke(view, new ViewVisibilityArgs(visible));

        public T GetView<T>(int? multipleViewInstanceId = null) where T : IView => (T)GetView(typeof(T), multipleViewInstanceId);

        public IView GetView(Type viewType, int? multipleViewInstanceId = null)
        {
            var service = Service;
            if (service == null)
                return null;

            if (viewType.GetInterface(nameof(IMultipleViewInstance)) != null && multipleViewInstanceId.HasValue == false)
            {
                Debug.LogError($"Failed to get view of type {viewType.Name}! No view id supplied!");
                return null;
            }

            return service.TryGet(viewType, out var view, multipleViewInstanceId) ? view : null;
        }

        public async void ShowViewAsync(Type viewType,
            VisibilityChangeType activeViewHideType = VisibilityChangeType.Regular,
            VisibilityChangeType newViewShowType = VisibilityChangeType.Regular,
            Action activeViewHidden = null,
            Action newViewShown = null,
            Action onError = null,
            UILayer layer = UILayer.Main,
            IViewData showData = null,
            int? multipleViewInstanceId = null
        )
        {
            var service = Service;
            if (IsRegistered(service, viewType, multipleViewInstanceId) == false)
            {
                string multipleInstanceIdS =
                    multipleViewInstanceId.HasValue ? multipleViewInstanceId.Value.ToString() : "null";
                Debug.LogError($"Failed to show new view! View of type {viewType?.Name} is not registered!\n" +
                               $"Supplied multipleInstanceId: {multipleInstanceIdS}");
                onError?.Invoke();
                return;
            }

            await WaitUntilCanBeShown();

            var viewLayer = ViewLayer.FromLegacy(layer);
            service.TryGet(viewType, out var view, multipleViewInstanceId);
            var activeOnLayer = service.GetCurrent(viewLayer);
            if (view != null && view == activeOnLayer)
            {
                Debug.LogWarning($"View of type {viewType.Name} is already active on layer {layer}");
                return;
            }

            _canBeShown = false;
            var showOptions = new ShowOptions
            {
                Instant = newViewShowType == VisibilityChangeType.Instant,
                Layer = viewLayer,
                InstanceId = multipleViewInstanceId,
                SkipBackStack = true,
            };

            void Fail(Exception e)
            {
                Debug.LogException(e);
                _canBeShown = true;
                onError?.Invoke();
            }

            if (activeOnLayer.IsAlive() == false) // Nothing to hide on the layer
            {
                try
                {
                    await service.Show(viewType, showData, showOptions);
                }
                catch (Exception e)
                {
                    Fail(e);
                    return;
                }

                _canBeShown = true;
                newViewShown?.Invoke();
                return;
            }

            // Hide all higher layers (they are not waited for)
            var layerCount = Enum.GetValues(typeof(UILayer)).Length;
            for (int i = (int)layer + 1; i < layerCount; i++)
            {
                var higher = service.GetCurrent(ViewLayer.FromLegacy((UILayer)i));
                if (higher.IsAlive() == false)
                    continue;

                // Already hiding (e.g. a popup closed by its own button whose hide animation is still running; it
                // leaves its layer when the hide finishes): let it finish. This used to return here, which left
                // CanBeShown false forever, so every later ShowViewAsync waited endlessly (fixed in HellTower first).
                if (higher.IsVisible() == false)
                    continue;

                service.Hide(higher, activeViewHideType == VisibilityChangeType.Instant).Forget();
            }

            try
            {
                if (activeViewHideType == VisibilityChangeType.Regular)
                {
                    await service.Hide(activeOnLayer, false);
                    activeViewHidden?.Invoke();
                    if (layer == UILayer.Main)
                        PreviousMainView = activeOnLayer;
                }
                else
                {
                    if (layer == UILayer.Main)
                        PreviousMainView = activeOnLayer;
                    await service.Hide(activeOnLayer, true);
                }

                await service.Show(viewType, showData, showOptions);
            }
            catch (Exception e)
            {
                Fail(e);
                return;
            }

            _canBeShown = true;
            newViewShown?.Invoke();
        }

        public void ShowViewAsync<T>(
            VisibilityChangeType activeViewHideType = VisibilityChangeType.Regular,
            VisibilityChangeType newViewShowType = VisibilityChangeType.Regular,
            Action activeViewHidden = null,
            Action newViewShown = null,
            Action onError = null,
            UILayer layer = UILayer.Main,
            IViewData showData = null,
            int? multipleViewInstanceId = null
        ) where T : IView => ShowViewAsync(typeof(T),
            activeViewHideType, newViewShowType, activeViewHidden, newViewShown, onError, layer, showData, multipleViewInstanceId);

        public void ShowViewAsPopupAsync<T>(
            Action onShown = null,
            Action onError = null,
            IViewData showData = null,
            int? multipleViewInstanceId = null
        ) where T : IView => ShowViewAsync<T>(newViewShown: onShown, onError: onError, showData: showData, layer: UILayer.Popups,
            multipleViewInstanceId: multipleViewInstanceId);

        public async UnifiedTask WaitUntilCanBeShown()
        {
            while (_canBeShown == false)
            {
#if UNITY_WEBGL
                // UniTask.Delay follows Time.timeScale by default: with the game paused (timeScale 0) this wait never
                // finished, so a view requested while another was still showing was never shown.
                await UnifiedTask.Delay(100, ignoreTimeScale: true);
#else
                await UnifiedTask.Delay(100);
#endif
            }
        }

        public async UnifiedTask ExecuteWhenCanBeShown(Action callback)
        {
            await WaitUntilCanBeShown();
            callback?.Invoke();
        }

        /// <summary>Creates a manager with its own view service for <paramref name="viewPrefabs"/> (direct
        /// references; they are all preloaded) and shows <paramref name="startViewType"/> instantly. Used by
        /// <c>UIInstaller</c> in older versions; the installer now binds the service in the container instead.</summary>
        public static UIManager Create(Type startViewType, params GameObject[] viewPrefabs) =>
            LegacyUi.CreateStandalone(startViewType, viewPrefabs);

        private static bool IsRegistered(ViewService service, Type viewType, int? multipleViewInstanceId)
        {
            if (service == null || viewType == null)
                return false;

            // Same rules as the old GetView: a multi-instance view needs an id
            if (viewType.GetInterface(nameof(IMultipleViewInstance)) != null)
            {
                if (multipleViewInstanceId.HasValue == false)
                {
                    Debug.LogError($"Failed to get view of type {viewType.Name}! No view id supplied!");
                    return false;
                }

                return service.IsRegistered(viewType, multipleViewInstanceId);
            }

            return service.IsRegistered(viewType);
        }

        private static string NameOf(IView view) => view != null && view.IsAlive() ? view.GameObject.name : "(unknown)";

#if UNITY_EDITOR
        [ContextMenu("Print all registered views")]
        private void EDITOR_PrintAllRegisteredViews()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("All registered views:");
            if (_service == null)
            {
                sb.AppendLine("(no view service)");
                Debug.Log(sb.ToString());
                return;
            }

            foreach (var info in _service.GetInstances())
            {
                sb.Append("=== ");
                sb.Append(info.View.GameObject.name);
                sb.Append("(");
                sb.Append(info.Entry.ViewType?.Name);
                sb.Append(")");
                if (info.Entry.IsMultiInstance)
                    sb.Append(" id: ").Append(info.InstanceId);
                sb.Append(" layer: ").Append(info.Layer.Name);
                sb.Append(". Is in hierarchy: ");
                sb.AppendLine(info.View.IsInHierarchy.ToString());
            }

            Debug.Log(sb.ToString());
        }
#endif
    }
}
