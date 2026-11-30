using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Services.Ads;
using Cysharp.Threading.Tasks;
using Core.Utilities;
using UI.ViewExtensions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Zenject;

#pragma warning disable CS0618 // Works with the legacy UIManager too

namespace UI.ViewBases
{
    /// <summary>
    /// Base of uGUI views. Each view is its own root <see cref="UnityEngine.Canvas"/> with its own
    /// <see cref="CanvasScaler"/> and <see cref="GraphicRaycaster"/>; the view service parents it under a plain
    /// <c>UI</c> object with no Canvas.
    /// </summary>
    /// <remarks>
    /// <para>Hide by disabling the canvases and raycasters (<see cref="SetVisible"/>), never with
    /// <c>SetActive(false)</c>: the GameObject stays active, so there is no OnEnable/OnDisable or layout rebuild.</para>
    /// <para>Data: <see cref="Show"/> and <see cref="ShowInstant"/> take an <see cref="IViewData"/>; implement
    /// <see cref="IBindableView{TData}"/> to get it typed through <c>Bind</c> (the view service calls it on show).
    /// UI-local state that should survive a rebuild goes through <see cref="CaptureState"/> /
    /// <see cref="RestoreState"/>.</para>
    /// <para>Works with the view service (injected) and with the legacy <see cref="UIManager"/>.</para>
    /// </remarks>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(Canvas))]
    public abstract class UICanvasView : MonoBehaviour, IView, ICapturableViewState
    {
        private static readonly Dictionary<Type, (FieldInfo field, Type viewType)[]> ShowButtonFields = new();

        public event EventHandler<ViewVisibilityArgs> VisibilityChanged;

        public event Action ShowStart;
        public event Action Shown;
        public event Action HideStart;
        public event Action Hidden;

        /// <summary>The legacy manager, if the project still uses one.</summary>
        protected UIManager UIManager
        {
            get
            {
                _uiManager ??= UIManager.Instance;
                _uiManager ??= FindAnyObjectByType<UIManager>();

                return _uiManager;
            }
        }
        /// <summary>The view service, when the view was created by it (or injected from a container that has one).</summary>
        protected IViewService ViewService => _viewService;
        protected Canvas Canvas => _canvas ??= GetComponent<Canvas>();
        protected IViewData ViewData { get; private set; }
        /// <summary>True during the <see cref="ShowInstant"/> that shows this instance in place of an instance of
        /// another variant (layout change). Show side effects that must not repeat (ads, analytics, sounds) can skip
        /// it; the automatic ad request on show start does.</summary>
        public bool IsShowingAfterRebuild { get; internal set; }
        public bool IsInHierarchy => _isInHierarchy;
        public GameObject GameObject => gameObject;
        bool IView.IsObjectAlive => this;

        private Action _onHide;
        private UIManager _uiManager;
        private IViewService _viewService;
        private bool _isInHierarchy;
        private bool _registeredInLegacyManager;
        private object _viewDataCached;
        private Canvas _canvas;
        private IViewExtension<IView>[] _extensions;
        private Canvas[] _canvases;
        private GraphicRaycaster[] _raycasters;
        private bool[] _canvasStates;
        private bool[] _raycasterStates;
        private bool _hiddenByCanvas;

        [Inject]
        private void InjectViewService([InjectOptional] IViewService viewService) => _viewService = viewService;

        protected virtual void Awake()
        {
            _extensions = GetComponents<IViewExtension<IView>>();
            List<(Button button, UnityAction onClick)> buttonCallbacks = new();
            SubscribeAttributeButtons(buttonCallbacks);
            AddButtonSubscriptions(buttonCallbacks);
            foreach (var buttonCallbackRecord in buttonCallbacks)
            {
                if (buttonCallbackRecord.button)
                    buttonCallbackRecord.button.onClick.AddListener(buttonCallbackRecord.onClick);
            }

            // Created by the view service: the service owns it. Views placed in a scene (also those that got the
            // service injected) still register with the legacy UIManager, if there is one.
            if (GetComponentInParent<ViewServiceRoot>(true) != null)
                return;

            _isInHierarchy = GetComponentInParent<UIManager>();
            if (!UIManager || _isInHierarchy)
                return;

            HideInstant();
            UIManager.RegisterView(this);
            _registeredInLegacyManager = true;
        }

        private void SubscribeAttributeButtons(List<(Button button, UnityAction onClick)> callbacks)
        {
            foreach (var (field, viewType) in GetShowButtonFields(GetType()))
            {
                var button = field.GetValue(this) as Button;
                if (button == null)
                {
                    Debug.LogWarning($"Button field {field.Name} in {GetType().Name} is null. ViewShowButtonAttribute will not work.", this);
                    continue;
                }

                callbacks.Add((button, () => ShowFromButton(viewType)));
            }
        }

        /// <summary>The <c>[ViewShowButton]</c> fields of a view type, found once per type (reflection is cached).</summary>
        private static (FieldInfo field, Type viewType)[] GetShowButtonFields(Type type)
        {
            if (ShowButtonFields.TryGetValue(type, out var cached))
                return cached;

            var result = new List<(FieldInfo, Type)>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.DeclaredOnly;
            for (var current = type; current != null && current != typeof(UICanvasView); current = current.BaseType)
            {
                foreach (var field in current.GetFields(flags))
                {
                    if (Attribute.GetCustomAttribute(field, typeof(ViewShowButtonAttribute)) is not ViewShowButtonAttribute attribute)
                        continue;

                    if (typeof(Button).IsAssignableFrom(field.FieldType) == false)
                    {
                        Debug.LogError($"Field {field.Name} in {type.Name} has ViewShowButtonAttribute but is not a Button.");
                        continue;
                    }

                    // An invalid view type is already logged by the attribute's constructor
                    if (attribute.ViewType == null || !typeof(IView).IsAssignableFrom(attribute.ViewType))
                        continue;

                    result.Add((field, attribute.ViewType));
                }
            }

            cached = result.ToArray();
            ShowButtonFields[type] = cached;
            return cached;
        }

        private void ShowFromButton(Type viewType)
        {
            // Views of the legacy scope keep going through the manager (its layer rules and PreviousMainView)
            if (UIManager && UIManager.IsLegacyView(viewType))
            {
                UIManager.ShowViewAsync(viewType);
                return;
            }

            if (_viewService != null && _viewService.IsRegistered(viewType))
            {
                _viewService.Show(viewType).Forget();
                return;
            }

            if (UIManager)
            {
                UIManager.ShowViewAsync(viewType);
                return;
            }

            Debug.LogError($"{GetType().Name}: can't show {viewType.Name}: it is not registered in the view service " +
                           "and there is no UIManager.", this);
        }

        protected virtual void Start()
        {
        }

        protected virtual void OnDestroy()
        {
            if (_registeredInLegacyManager && UIManager)
                UIManager.UnRegisterView(this);
        }

        public virtual void Show(Action onComplete = null, Action onHide = null, IViewData data = null)
        {
            ViewData = data;
            if (data != null)
                _viewDataCached = data;

            NotifyShowStart();
            ShowStart?.Invoke();

            _onHide = onHide;
            ShowVisually(() =>
            {
                onComplete?.Invoke();

                NotifyShown();

                Shown?.Invoke();
                VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(true));
            });
        }

        public void Hide(Action onComplete = null)
        {
            NotifyHideStart();

            HideStart?.Invoke();
            HideVisually(() =>
            {
                onComplete?.Invoke();
                _onHide?.Invoke();
                _onHide = null;

                NotifyHidden();

                Hidden?.Invoke();
                VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(false));
            });
        }

        protected abstract void ShowVisually(Action onComplete = null);
        protected abstract void HideVisually(Action onComplete = null);

        public virtual void ShowInstant(IViewData data = null)
        {
            ViewData = data;
            if (data != null)
                _viewDataCached = data;

            NotifyShowStart();
            ShowInstantVisually();
            NotifyShown();

            VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(true));
        }

        public void HideInstant()
        {
            NotifyHideStart();
            HideInstantVisually();
            NotifyHidden();

            VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(false));
        }

        protected abstract void ShowInstantVisually();
        protected abstract void HideInstantVisually();

        private void NotifyShowStart()
        {
            OnShowStart();
            if (_extensions == null) return;
            foreach (var extension in _extensions)
                extension.ShowStart();
        }

        private void NotifyShown()
        {
            OnShown();
            if (_extensions == null) return;
            foreach (var extension in _extensions)
                extension.Shown();
        }

        private void NotifyHideStart()
        {
            OnHideStart();
            if (_extensions == null) return;
            foreach (var extension in _extensions)
                extension.HideStart();
        }

        private void NotifyHidden()
        {
            OnHidden();
            if (_extensions == null) return;
            foreach (var extension in _extensions)
                extension.Hidden();
        }

        protected virtual void OnShowStart() {}
        protected virtual void OnShown() {}
        protected virtual void OnHideStart() {}
        protected virtual void OnHidden() {}

        protected virtual void AddButtonSubscriptions(List<(Button button, UnityAction onClick)> callbacks){}

        /// <summary>Shows the previous view of this view's layer (the view service's back-stack), or the legacy
        /// manager's previous main view.</summary>
        protected void BackToPreviousView() => BackToPreviousViewAsync().Forget();

        private async UniTaskVoid BackToPreviousViewAsync()
        {
            if (_viewService != null)
            {
                var layer = _viewService.TryGetLayer(this, out var own) ? own : ViewLayer.Default;
                if (await _viewService.Back(layer))
                    return;
            }

            // Nothing on the service's back-stack (or no service): the legacy manager's previous main view
            if (UIManager && UIManager.PreviousMainView.IsAlive())
                UIManager.ShowViewAsync(UIManager.PreviousMainView.GetType());
        }

        protected T GetViewData<T>(bool useCached = true)
        {
            if (ViewData != null)
                return ViewData.Get<T>();

            if (useCached && _viewDataCached is T dataCached)
                return dataCached;

            return default;
        }

        /// <summary>
        /// Shows or hides the view without deactivating it: turns this view's canvases (the root and nested ones) and
        /// graphic raycasters on or off. Nested canvases and raycasters that were already off stay off when shown.
        /// </summary>
        protected void SetVisible(bool visible)
        {
            if (visible == false)
            {
                if (_hiddenByCanvas)
                    return;

                RefreshVisibilityTargets();
                for (int i = 0; i < _canvases.Length; i++)
                {
                    _canvasStates[i] = _canvases[i] != null && _canvases[i].enabled;
                    if (_canvases[i] != null)
                        _canvases[i].enabled = false;
                }

                for (int i = 0; i < _raycasters.Length; i++)
                {
                    _raycasterStates[i] = _raycasters[i] != null && _raycasters[i].enabled;
                    if (_raycasters[i] != null)
                        _raycasters[i].enabled = false;
                }

                _hiddenByCanvas = true;
                return;
            }

            if (_hiddenByCanvas)
            {
                for (int i = 0; i < _canvases.Length; i++)
                {
                    if (_canvases[i] != null)
                        _canvases[i].enabled = _canvasStates[i];
                }

                for (int i = 0; i < _raycasters.Length; i++)
                {
                    if (_raycasters[i] != null)
                        _raycasters[i].enabled = _raycasterStates[i];
                }

                _hiddenByCanvas = false;
            }

            // A view that older code deactivated comes back too
            if (gameObject.activeSelf == false)
                gameObject.SetActive(true);
            Canvas.enabled = true;
        }

        /// <summary>Finds this view's canvases and raycasters again (after adding nested canvases at runtime). Does
        /// nothing while the view is hidden.</summary>
        protected void RefreshVisibilityTargets()
        {
            if (_hiddenByCanvas)
                return;

            _canvases = GetComponentsInChildren<Canvas>(true);
            _raycasters = GetComponentsInChildren<GraphicRaycaster>(true);
            _canvasStates = new bool[_canvases.Length];
            _raycasterStates = new bool[_raycasters.Length];
        }

        /// <summary>Same as <see cref="SetVisible"/>. Kept for older view bases; it no longer deactivates the GameObject.</summary>
        protected void SetActive(bool isActive) => SetVisible(isActive);

        public virtual bool IsVisible() => gameObject.activeSelf && Canvas.enabled;

        object ICapturableViewState.Capture() => CaptureState();
        void ICapturableViewState.Restore(object state) => RestoreState(state);

        /// <summary>UI-local state to carry over when the view is rebuilt for a new layout (scroll position, selected
        /// tab, text field contents). Game state belongs to controllers. Null by default.</summary>
        protected virtual object CaptureState() => null;

        /// <summary>Gets what <see cref="CaptureState"/> returned on the old instance, after the new one was bound.</summary>
        protected virtual void RestoreState(object state)
        {
        }

#if UNITY_EDITOR
        protected virtual void OnValidate()
        {
            UnityEditor.EditorApplication.delayCall -= ValidateCanvases;
            UnityEditor.EditorApplication.delayCall += ValidateCanvases;
        }

        /// <summary>
        /// Adds the components a view canvas needs: a <see cref="CanvasScaler"/> and <see cref="GraphicRaycaster"/> on
        /// the root canvas, and a <see cref="GraphicRaycaster"/> on nested canvases that hold buttons or other
        /// selectables (without one they get no clicks: the parent's raycaster doesn't see graphics of another canvas).
        /// Only changes prefabs open in Prefab Mode and plain scene objects; prefab instances only get a warning.
        /// </summary>
        private void ValidateCanvases()
        {
            if (this == null || Application.isPlaying || UnityEditor.EditorUtility.IsPersistent(gameObject))
                return;

            var canEdit = UnityEditor.PrefabUtility.IsPartOfPrefabInstance(gameObject) == false;
            var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(gameObject);
            var isRoot = stage != null
                ? stage.prefabContentsRoot == gameObject
                : transform.parent == null || transform.parent.GetComponentInParent<Canvas>(true) == null;

            if (isRoot && GetComponent<Canvas>() != null)
            {
                if (GetComponent<CanvasScaler>() == null)
                    FixMissing<CanvasScaler>(gameObject, canEdit, "the view's root canvas has no CanvasScaler");
                if (GetComponent<GraphicRaycaster>() == null)
                    FixMissing<GraphicRaycaster>(gameObject, canEdit, "the view's root canvas has no GraphicRaycaster");
            }

            foreach (var nested in GetComponentsInChildren<Canvas>(true))
            {
                if (nested.gameObject == gameObject || nested.GetComponent<GraphicRaycaster>() != null)
                    continue;

                if (HasOwnSelectables(nested))
                    FixMissing<GraphicRaycaster>(nested.gameObject, canEdit,
                        $"nested canvas '{nested.name}' has buttons or other selectables but no GraphicRaycaster, so they get no clicks");
            }
        }

        private void FixMissing<TComponent>(GameObject target, bool canEdit, string problem) where TComponent : Component
        {
            if (canEdit == false)
            {
                Debug.LogWarning($"{name}: {problem}. Fix it in the prefab.", target);
                return;
            }

            UnityEditor.Undo.AddComponent<TComponent>(target);
            Debug.LogWarning($"{name}: {problem}; added one.", target);
        }

        private static bool HasOwnSelectables(Canvas canvas)
        {
            foreach (var selectable in canvas.GetComponentsInChildren<Selectable>(true))
            {
                if (selectable.GetComponentInParent<Canvas>(true) == canvas)
                    return true;
            }

            return false;
        }
#endif
    }

    public abstract class UICanvasView<T> : UICanvasView where T : UICanvasViewParameters
    {
        protected T Parameters => _parameters;
        
        [SerializeField] private T _parameters;
        private AutomaticAdRequest _showStartAdRequest;
        
        protected sealed override void Awake()
        {
            VisibilityChanged += (sender, args) => Parameters.InvokeUnityEvent(Parameters.UnityEvents.OnVisibilityChanged, args.IsVisible);
            Shown += () => Parameters.InvokeUnityEvent(Parameters.UnityEvents.OnShown);
            Hidden += () => Parameters.InvokeUnityEvent(Parameters.UnityEvents.OnHidden);
            ShowStart += () => Parameters.InvokeUnityEvent(Parameters.UnityEvents.OnShowStart);
            HideStart += () => Parameters.InvokeUnityEvent(Parameters.UnityEvents.OnHideStart);
            
            OnAwakeEarly();
            _showStartAdRequest = new AutomaticAdRequest(Parameters.CallAdOnShowStart);
            foreach (var behaviour in _parameters.EnableOnStart)
            {
                if (behaviour)
                    behaviour.enabled = true;
            }
            base.Awake();
            OnAwakeLate();
        }

        protected sealed override void OnDestroy()
        {
            base.OnDestroy();
            OnDestroyView();
        }

        protected sealed override void Start()
        {
            base.Start();
            OnStart();
        }

        public sealed override void Show(Action onComplete = null, Action onHide = null, IViewData data = null)
        {
            _showStartAdRequest?.Invoke();
            base.Show(onComplete, onHide, data);
        }
        
        public sealed override void ShowInstant(IViewData data = null)
        {
            if (IsShowingAfterRebuild == false)
                _showStartAdRequest?.Invoke();
            base.ShowInstant(data);
        }
        
        protected virtual void OnAwakeEarly(){}
        protected virtual void OnAwakeLate(){}
        protected virtual void OnStart(){}
        protected virtual void OnDestroyView(){}
    }

    [Serializable]
    public abstract class UICanvasViewParameters
    {
        [field: SerializeField] public PlatformSpecification CallAdOnShowStart { get; private set; } = PlatformSpecification.None;

        [field: SerializeField] public Behaviour[] EnableOnStart { get; private set; } = Array.Empty<Behaviour>();
        [field: SerializeField] public bool CallUnityEvents { get; private set; } = false;
        [field: SerializeField] public UICanvasViewUnityEvents UnityEvents { get; private set; }
        
        internal void InvokeUnityEvent(UnityEvent unityEvent)
        {
            if (!CallUnityEvents) 
                return;
            
            unityEvent?.Invoke();
        }
        
        internal void InvokeUnityEvent(UnityEvent<bool> unityEvent, bool value)
        {
            if (!CallUnityEvents) 
                return;
            
            unityEvent?.Invoke(value);
        }
    }

    [Serializable]
    public struct UICanvasViewUnityEvents
    {
        public UnityEvent OnShowStart;
        public UnityEvent OnShown;
        public UnityEvent OnHideStart;
        public UnityEvent OnHidden;
        
        public UnityEvent<bool> OnVisibilityChanged;
    }

    [AttributeUsage(AttributeTargets.Field)]
    public class ViewShowButtonAttribute : Attribute
    {
        public Type ViewType { get; }

        public ViewShowButtonAttribute(Type viewType)
        {
            if (viewType == null)
            {
                Debug.LogError("ViewType cannot be null in ViewShowButtonAttribute.");
                return;
            }

            if (!typeof(IView).IsAssignableFrom(viewType))
            {
                Debug.LogError($"Type {viewType.Name} does not implement IView. ViewShowButtonAttribute requires a type that implements IView.");
            }

            ViewType = viewType;
        }
    }
}