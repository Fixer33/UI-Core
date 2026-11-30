using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UI
{
    /// <summary>How <see cref="IViewService.Show{T}"/> shows a view.</summary>
    public struct ShowOptions
    {
        /// <summary>Instance id, for multi-instance views (<see cref="IMultipleViewInstance"/>).</summary>
        public int? InstanceId;
        /// <summary>Hide the current view of the layer and show the new one without animations.</summary>
        public bool Instant;
        /// <summary>Don't push the view this one replaces onto the layer's back-stack.</summary>
        public bool SkipBackStack;
        /// <summary>Show the view on this layer instead of its entry's layer, and keep it there. The legacy
        /// <c>UIManager</c> picks the layer per call; new code gives the layer to the entry.</summary>
        public ViewLayer? Layer;

        public static ShowOptions Instantly => new() { Instant = true };
        public static ShowOptions ForInstance(int id) => new() { InstanceId = id };

        public ShowOptions WithInstanceId(int id)
        {
            InstanceId = id;
            return this;
        }

        public ShowOptions OnLayer(ViewLayer layer)
        {
            Layer = layer;
            return this;
        }
    }

    /// <summary>
    /// Shows and hides views. Replaces <c>UIManager</c>. Views are looked up in the active state's entries first,
    /// then in the global ones; instances are created on demand (or preloaded) and released with their state.
    /// </summary>
    /// <remarks>
    /// <para>Each layer runs its show/hide/back requests one after another in call order (awaited, no polling); different
    /// layers don't block each other. One view is current per layer; replacing it pushes the old one onto the layer's
    /// back-stack.</para>
    /// <para>Calls fail with exceptions (an unknown view, a load that failed); <c>.Forget()</c> logs them.</para>
    /// </remarks>
    public interface IViewService
    {
        /// <summary>(view, visible) whenever a view managed by the service is shown or hidden.</summary>
        event Action<IView, bool> VisibilityChanged;

        /// <summary>(old view, new view) after a visible view was rebuilt for a new screen layout (another variant
        /// was selected). The new instance is shown, bound with the data the view was last shown with and has the
        /// old one's captured state (<see cref="ICapturableViewState"/>); the old one is destroyed. Code that keeps
        /// view references, or subscribed to the old view's events, must switch to the new view here. Prefer resolving
        /// views through <see cref="TryGet{T}"/> when needed instead of caching them.</summary>
        event Action<IView, IView> ViewRebuilt;

        /// <summary>Shows a view on its layer: loads and instantiates it if needed, binds <paramref name="data"/>
        /// (<see cref="IBindableView"/>), hides the layer's current view and, when the layer hides the layers above it,
        /// their views. Completes when the view is shown.</summary>
        /// <exception cref="InvalidOperationException">No entry for the view in the active state or global scope.</exception>
        UniTask<T> Show<T>(IViewData data = null, ShowOptions options = default, CancellationToken ct = default)
            where T : IView;

        /// <inheritdoc cref="Show{T}"/>
        UniTask<IView> Show(Type viewType, IViewData data = null, ShowOptions options = default,
            CancellationToken ct = default);

        /// <summary>Hides a view if it is instantiated and visible. Its layer then has no current view.</summary>
        UniTask Hide<T>(bool instant = false, int? instanceId = null) where T : IView;

        /// <inheritdoc cref="Hide{T}"/>
        UniTask Hide(Type viewType, bool instant = false, int? instanceId = null);

        /// <summary>Hides a view instance managed by the service.</summary>
        UniTask Hide(IView view, bool instant = false);

        /// <summary>Hides the current view of <paramref name="layer"/> and shows the previous one from the layer's
        /// back-stack (with the data it was last shown with).</summary>
        /// <returns>False when the back-stack is empty (nothing changes).</returns>
        UniTask<bool> Back(ViewLayer layer = default, bool instant = false);

        /// <summary>The view, only when it is instantiated. Never loads anything.</summary>
        bool TryGet<T>(out T view, int? instanceId = null) where T : IView;

        /// <inheritdoc cref="TryGet{T}"/>
        bool TryGet(Type viewType, out IView view, int? instanceId = null);

        /// <summary>Starts loading and instantiating a view (hidden) that is likely to be shown next.</summary>
        UniTask Warm<T>(int? instanceId = null, CancellationToken ct = default) where T : IView;

        /// <inheritdoc cref="Warm{T}"/>
        UniTask Warm(Type viewType, int? instanceId = null, CancellationToken ct = default);

        /// <summary>True when the active state or the global scope has an entry for the view.</summary>
        bool IsRegistered(Type viewType, int? instanceId = null);

        /// <summary>The current view of <paramref name="layer"/>, or null.</summary>
        IView GetCurrent(ViewLayer layer);

        /// <summary>The layer of a view managed by the service.</summary>
        bool TryGetLayer(IView view, out ViewLayer layer);
    }

    /// <summary>
    /// Implemented by transition views (usually Loading) that show the state machine's progress. The view service
    /// forwards <c>IStateTransitionPresenter.ReportProgress</c> to it.
    /// </summary>
    public interface ITransitionProgressView : IView
    {
        /// <param name="progress">0..1, never going back during one transition.</param>
        void SetProgress(float progress);
    }
}
