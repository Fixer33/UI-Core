using System;
using System.Collections.Generic;
using Core.Content;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using Zenject;
using Object = UnityEngine.Object;

#pragma warning disable CS0618 // Wires the legacy API

namespace UI
{
    /// <summary>A view service made without Zenject, with what it needs to be disposed.</summary>
    internal sealed class StandaloneViewService : IDisposable
    {
        private readonly UILayerSettings _layers;

        public StandaloneViewService(ViewService service, ContentScope global, UILayerSettings layers)
        {
            Service = service;
            Global = global;
            _layers = layers;
        }

        public ViewService Service { get; }
        public ContentScope Global { get; }

        public void Dispose()
        {
            Service.Dispose();
            Global.Dispose();
            if (_layers != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(_layers);
                else
                    Object.DestroyImmediate(_layers);
            }
        }
    }

    /// <summary>What <see cref="LegacyViewsBootstrap"/> needs from the installer.</summary>
    internal sealed class LegacyViewsRequest
    {
        public LegacyViewsRequest(UIManager manager, IReadOnlyList<ViewEntry> entries, Type startViewType)
        {
            Manager = manager;
            Entries = entries;
            StartViewType = startViewType;
        }

        public UIManager Manager { get; }
        public IReadOnlyList<ViewEntry> Entries { get; }
        public Type StartViewType { get; }
    }

    /// <summary>
    /// Wires the legacy <see cref="UIInstaller"/> and <see cref="UIManager.Create"/> to <see cref="ViewService"/>:
    /// one global "Legacy" scope with the installer's prefabs (direct references, all
    /// <see cref="ViewLoadPolicy.Preload"/> + <see cref="ViewKeepPolicy.KeepWhileState"/>), a <see cref="UIManager"/>
    /// facade, and the start view shown instantly.
    /// </summary>
    /// <remarks>
    /// <b>With a <c>GameStatesConfig</c></b> (a Global Views module bound a <see cref="ViewService"/> before the
    /// installer ran) the legacy scope is attached to that service. <b>Without one</b> the installer binds its own
    /// service (global scope empty, layers from the installer or the defaults plus the legacy layers), so legacy mode
    /// works alone. Install <c>UIInstaller</c> after the Game States Installer.
    /// </remarks>
    internal static class LegacyUi
    {
        /// <summary>One entry per prefab: the prefab's view type, layer Default, one direct variant, Preload and
        /// KeepWhileState. Prefabs without an <see cref="IView"/> are skipped with a warning.</summary>
        public static ViewEntry[] BuildEntries(IEnumerable<GameObject> prefabs)
        {
            var entries = new List<ViewEntry>();
            if (prefabs == null)
                return entries.ToArray();

            foreach (var prefab in prefabs)
            {
                var view = prefab != null ? prefab.GetComponent<IView>() : null;
                if (view == null)
                {
                    Debug.LogWarning(ViewService.LOG_PREFIX + $"UIInstaller: '{(prefab != null ? prefab.name : "null")}' " +
                                     "has no IView on its root and was skipped.");
                    continue;
                }

                var entry = new ViewEntry(view.GetType(), ViewLayer.Default, ViewVariant.FromPrefab(prefab))
                    .WithLoad(ViewLoadPolicy.Preload)
                    .WithKeep(ViewKeepPolicy.KeepWhileState);
                if (view is IMultipleViewInstance multiple)
                    entry.WithInstanceId(multiple.GetMultipleViewId());
                entries.Add(entry);
            }

            return entries.ToArray();
        }

        /// <summary>Installs legacy mode into <paramref name="container"/>: binds the service when there is none,
        /// creates the <see cref="UIManager"/> (available as <c>UIManager.Instance</c> right away) and queues the
        /// legacy scope to be attached when the container is resolved.</summary>
        public static UIManager Install(DiContainer container, Type startViewType, GameObject[] prefabs,
            EventSystem eventSystemPrefab, UILayerSettings layers)
        {
            if (container.HasBinding<ViewService>() == false)
                BindOwnService(container, layers);

            var entries = BuildEntries(prefabs);
            var manager = CreateManagerObject(eventSystemPrefab);
            manager.SetStartViewType(startViewType);
            manager.ExpectService();
            container.InjectGameObject(manager.gameObject);

            container.BindInstance(new LegacyViewsRequest(manager, entries, startViewType));
            container.Bind<LegacyViewsBootstrap>().AsSingle().NonLazy();
            return manager;
        }

        /// <summary>The service of legacy mode without game states: no Zenject, no layout service (variants are not
        /// rebuilt on layout changes), the default layers plus the legacy ones. Disposed with its manager.</summary>
        public static StandaloneViewService CreateStandaloneService()
        {
            var layers = UILayerSettings.CreateLegacy();
            var container = new DiContainer();
            var global = new ContentScope(ContentScope.GlobalId);
            var settings = new ViewServiceSettings(layers, null, null, "UI Views");
            var service = new ViewService(container, settings, global);
            container.Bind<IViewService>().FromInstance(service);
            container.Bind<ViewService>().FromInstance(service);

            return new StandaloneViewService(service, global, layers);
        }

        /// <summary><see cref="UIManager.Create"/>: a standalone service owned by the manager.</summary>
        public static UIManager CreateStandalone(Type startViewType, GameObject[] prefabs)
        {
            var owned = CreateStandaloneService();
            var manager = CreateManagerObject(null);
            manager.SetStartViewType(startViewType);
            manager.Attach(owned.Service, true);
            manager.SetOwned(owned);

            var entries = BuildEntries(prefabs);
            var registry = owned.Service.AttachLegacy(entries);
            StartAsync(owned.Service, registry, startViewType).Forget();
            return manager;
        }

        private static UIManager CreateManagerObject(EventSystem eventSystemPrefab)
        {
            var uiObj = new GameObject("UI");
            if (Application.isPlaying)
                Object.DontDestroyOnLoad(uiObj);
            var manager = uiObj.AddComponent<UIManager>();
            if (eventSystemPrefab != null)
                Object.Instantiate(eventSystemPrefab, uiObj.transform);
            return manager;
        }

        private static void BindOwnService(DiContainer container, UILayerSettings layers)
        {
            var settings = new ViewServiceSettings(layers != null ? layers : UILayerSettings.CreateLegacy(), null, null,
                "UI Views");
            container.BindInstance(settings);

            var global = new ContentScope(ContentScope.GlobalId);
            container.Bind<ContentScope>().FromInstance(global);
            container.Bind<ContentScope>().WithId(ContentScope.GlobalId).FromInstance(global);
            container.Bind<IDisposable>().FromInstance(global);
            container.BindInterfacesAndSelfTo<ViewService>().AsSingle().NonLazy();
        }

        /// <summary>Preloads the legacy views, registers views nested inside them (the old manager registered every
        /// <see cref="IView"/> under its root) and shows the start view instantly.</summary>
        public static async UniTaskVoid StartAsync(ViewService service, ViewRegistry registry, Type startViewType)
        {
            try
            {
                await service.PreloadAsync(registry);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            RegisterNestedViews(service, registry);

            if (startViewType == null)
                return;

            try
            {
                if (service.IsRegistered(startViewType) == false)
                {
                    Debug.LogWarning(ViewService.LOG_PREFIX + $"The start view {startViewType.Name} is not a registered view.");
                    return;
                }

                // A view shown while the views were loading wins
                if (service.GetCurrent(ViewLayer.Default) == null)
                    await service.Show(startViewType, null, ShowOptions.Instantly.OnLayer(ViewLayer.Default));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private static void RegisterNestedViews(ViewService service, ViewRegistry registry)
        {
            var roots = new List<IView>();
            foreach (var info in service.GetInstances())
            {
                if (info.Registry == registry)
                    roots.Add(info.View);
            }

            foreach (var root in roots)
            {
                if (root.IsAlive() == false)
                    continue;

                foreach (var nested in root.GameObject.GetComponentsInChildren<IView>(true))
                {
                    if (ReferenceEquals(nested, root) || nested.GameObject == root.GameObject)
                        continue;

                    nested.HideInstant();
                    if (service.RegisterExternal(nested) == false)
                        Debug.LogError($"Failed to register nested view {nested.GameObject.name}({nested.GetType().Name}): " +
                                       "a view of the same type is already registered.");
                }
            }
        }
    }

    /// <summary>
    /// Created when the container is resolved (non-lazy): attaches the legacy scope to the view service the
    /// container has, connects the <see cref="UIManager"/> and starts preloading and showing the start view.
    /// </summary>
    internal sealed class LegacyViewsBootstrap
    {
        [Inject]
        public LegacyViewsBootstrap(DiContainer container, LegacyViewsRequest request)
        {
            var services = container.ResolveAll<ViewService>();
            if (services.Count != 1)
                throw new InvalidOperationException(
                    $"UIInstaller found {services.Count} view services in the container. Install the Game States Installer " +
                    "before the UI Installer (the UI Installer binds its own service only when none is bound yet).");

            var service = services[0];
            var registry = service.AttachLegacy(request.Entries, container);
            request.Manager.Attach(service, false);
            LegacyUi.StartAsync(service, registry, request.StartViewType).Forget();
        }
    }
}
