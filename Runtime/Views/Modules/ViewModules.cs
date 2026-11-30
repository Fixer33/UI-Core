using System;
using System.Collections.Generic;
using System.Threading;
using Core.Content;
using Core.States;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using Zenject;

namespace UI
{
    /// <summary>
    /// Config module (on <see cref="GameStatesConfig"/>) that installs the view service: binds
    /// <see cref="ViewService"/> as <see cref="IViewService"/> and as the state machine's
    /// <see cref="IStateTransitionPresenter"/>, the UI layers, and the global views (Loading, Blank, Paywall, ...).
    /// </summary>
    [Serializable]
    public sealed class GlobalViewsModule : GameStatesConfigModule
    {
        [Tooltip("The project's UI layers (Project Settings → Fixer33 → UI Layers creates it at " +
                 UILayerSettings.DefaultAssetPath + ")")]
        [SerializeField] private UILayerSettings _layers;
        [Tooltip("Instantiated under the UI root when the scene has no EventSystem")]
        [SerializeField] private EventSystem _eventSystemPrefab;
        [Tooltip("Views of the global scope; they live all session")]
        [SerializeField] private List<ViewEntry> _views = new();

        public GlobalViewsModule()
        {
        }

        public GlobalViewsModule(UILayerSettings layers, params ViewEntry[] views)
        {
            _layers = layers;
            _views = new List<ViewEntry>(views ?? Array.Empty<ViewEntry>());
        }

        public UILayerSettings Layers => _layers;
        public IReadOnlyList<ViewEntry> Views => _views;

        public override void InstallBindings(DiContainer globalContainer, GameStatesConfig config)
        {
            globalContainer.BindInstance(new ViewServiceSettings(_layers, _views, _eventSystemPrefab));
            globalContainer.BindInterfacesAndSelfTo<ViewService>().AsSingle().NonLazy();
            globalContainer.Bind<ViewRegistry>().FromResolveGetter<ViewService>(service => service.Global).AsSingle();
        }

        public override string Describe() => $"Global views ({_views.Count})";
    }

    /// <summary>
    /// State module (on a <see cref="GameStateDefinition"/>) with the state's views. They are registered when the
    /// state is entered, the <see cref="ViewLoadPolicy.Preload"/> ones are instantiated during the transition, and all
    /// of them are hidden, destroyed and released when it exits. Needs a <see cref="GlobalViewsModule"/> on the config.
    /// </summary>
    [Serializable]
    public sealed class StateViewsModule : GameStateModule
    {
        [SerializeField] private List<ViewEntry> _views = new();

        public StateViewsModule()
        {
        }

        public StateViewsModule(params ViewEntry[] views) =>
            _views = new List<ViewEntry>(views ?? Array.Empty<ViewEntry>());

        public IReadOnlyList<ViewEntry> Views => _views;

        public override void InstallBindings(GameStateContext state)
        {
            var service = ResolveService(state);
            var registry = service.AttachState(state, _views);
            state.Container.Bind<ViewRegistry>().FromInstance(registry).AsSingle();
        }

        public override UniTask EnterAsync(GameStateContext state, IProgress<float> progress, CancellationToken ct)
        {
            var service = ResolveService(state);
            return service.PreloadAsync(service.GetRegistry(state), progress, ct);
        }

        public override UniTask ExitAsync(GameStateContext state)
        {
            var service = ResolveService(state, false);
            return service != null ? service.HideAllAsync(service.GetRegistry(state)) : UniTask.CompletedTask;
        }

        public override void Release(GameStateContext state) => ResolveService(state, false)?.DetachState(state);

        public override string Describe()
        {
            var preload = 0;
            foreach (var view in _views)
            {
                if (view?.Load == ViewLoadPolicy.Preload)
                    preload++;
            }

            return $"Views ({_views.Count}, {preload} preloaded)";
        }

        private static ViewService ResolveService(GameStateContext state, bool required = true)
        {
            var service = state.Container.TryResolve<ViewService>();
            if (service == null && required)
                throw new InvalidOperationException(
                    $"State '{state.Id}' has a views module, but no view service is bound. Add a Global Views module to the game states config.");
            return service;
        }
    }
}
