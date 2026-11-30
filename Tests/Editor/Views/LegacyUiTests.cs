using System;
using System.Collections.Generic;
using System.Reflection;
using Core.Content;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Zenject;
using Object = UnityEngine.Object;

#pragma warning disable CS0618 // These tests are about the legacy API

namespace UI.Editor.Tests.Views
{
    /// <summary>
    /// The legacy <see cref="UIInstaller"/> / <see cref="UIManager"/> API on top of the view service: the same
    /// results and callback order as the old manager, with and without a game states config in the container.
    /// </summary>
    public class LegacyUiTests
    {
        private readonly List<Object> _created = new();
        private SyncViewInstantiator _instantiator;
        private DiContainer _container;
        private ViewService _service;
        private UIManager _manager;

        [SetUp]
        public void SetUp()
        {
            TestViewBase.Log.Clear();
            _instantiator = new SyncViewInstantiator();
            _container = new DiContainer();
            _container.Bind<IViewInstantiator>().FromInstance(_instantiator);
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            if (_manager != null)
                Object.DestroyImmediate(_manager.gameObject);
            _manager = null;

            var layers = _service?.Layers;
            _service?.Dispose();
            _service = null;
            if (layers != null)
                Object.DestroyImmediate(layers);

            foreach (var created in _created)
            {
                if (created != null)
                    Object.DestroyImmediate(created);
            }

            _created.Clear();
            TestViewBase.Log.Clear();
        }

        #region Installer

        [Test]
        public void InstallerShowsTheStartViewInstantlyAndKeepsTheOthersHidden()
        {
            var main = Prefab<TestMainView>();
            var other = Prefab<TestOtherView>();
            var popup = Prefab<TestPopupView>();

            Install(typeof(TestMainView), main, other, popup);

            Assert.IsNotNull(UIManager.Instance, "UIManager.Instance is available after the installer ran");
            Assert.IsTrue(UIManager.Instance.GetView<TestMainView>().IsVisible());
            Assert.IsFalse(UIManager.Instance.GetView<TestOtherView>().IsVisible());
            Assert.IsFalse(UIManager.Instance.GetView<TestPopupView>().IsVisible());
            CollectionAssert.AreEqual(new[] { "show instant TestMainView" }, TestViewBase.Log);
            Assert.AreSame(UIManager.Instance.GetView<TestMainView>(), _service.GetCurrent(ViewLayer.Default));
        }

        [Test]
        public void LegacyEntriesArePreloadedAndKeptAndUseDirectPrefabs()
        {
            var main = Prefab<TestMainView>();
            var other = Prefab<TestOtherView>();

            Install(typeof(TestMainView), main, other);

            Assert.IsNotNull(_service.Legacy);
            Assert.AreEqual(2, _service.Legacy.Entries.Count);
            foreach (var entry in _service.Legacy.Entries)
            {
                Assert.AreEqual(ViewLoadPolicy.Preload, entry.Load);
                Assert.AreEqual(ViewKeepPolicy.KeepWhileState, entry.Keep);
                Assert.AreEqual(ViewLayer.Default, entry.Layer);
                Assert.AreEqual(1, entry.Variants.Count);
                Assert.IsNotNull(entry.Variants[0].DirectPrefab);
                Assert.IsTrue(entry.Variants[0].HasPrefab);
            }

            Assert.AreEqual(2, _service.GetInstances().Count, "Both views are instantiated right after the container resolved");
            Assert.AreEqual(0, _instantiator.Instantiated, "Legacy views are instantiated synchronously, as before");
            Assert.AreEqual(0, _service.Global.Entries.Count, "No Addressables views are involved");
        }

        [Test]
        public void WithoutAGameStatesConfigTheInstallerBindsItsOwnService()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());

            Assert.IsNotNull(_service);
            Assert.AreSame(_service, _container.Resolve<ViewService>());
            Assert.AreSame(_service, _container.Resolve<IViewService>());
            Assert.IsTrue(_service.Layers.HasLegacyLayers);
        }

        [Test]
        public void WithAGameStatesConfigTheLegacyScopeJoinsItsService()
        {
            var layers = Track(UILayerSettings.CreateDefault());
            var globalContent = new ContentScope(ContentScope.GlobalId, DirectContentBackend.Instance);
            _container.Bind<ContentScope>().FromInstance(globalContent);
            _container.Bind<ContentScope>().WithId(ContentScope.GlobalId).FromInstance(globalContent);
            new GlobalViewsModule(layers, new ViewEntry(typeof(TestHudView), ViewLayer.Default,
                ViewVariant.FromPrefab(Prefab<TestHudView>()))).InstallBindings(_container, null);
            var configService = _container.Resolve<ViewService>();

            Install(typeof(TestMainView), Prefab<TestMainView>());

            Assert.AreSame(configService, _service, "No second service is made");
            Assert.AreEqual(1, _service.Legacy.Entries.Count);
            Assert.IsTrue(UIManager.Instance.GetView<TestMainView>().IsVisible());
            Assert.IsTrue(_service.IsRegistered(typeof(TestHudView)), "The config's global views stay");
            Assert.IsTrue(_service.Layers.HasLegacyLayers, "Legacy layers were added to a copy of the layers asset");
            Assert.IsFalse(layers.HasLegacyLayers, "The layers asset itself is not changed");
            globalContent.Dispose();
        }

        [Test]
        public void ServiceCreatedViewsAreNotTreatedAsSceneViews()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());

            var main = UIManager.Instance.GetView<TestMainView>();

            Assert.IsNotNull(main.GameObject.GetComponentInParent<ViewServiceRoot>(true));
            Assert.IsFalse(_service.UnregisterExternal(main), "A service made view is not an external one");
        }

        #endregion

        #region ShowViewAsync callbacks

        [TestCase(VisibilityChangeType.Regular, VisibilityChangeType.Regular,
            new[] { "hide TestMainView", "activeViewHidden", "show TestOtherView", "newViewShown" })]
        [TestCase(VisibilityChangeType.Regular, VisibilityChangeType.Instant,
            new[] { "hide TestMainView", "activeViewHidden", "show instant TestOtherView", "newViewShown" })]
        [TestCase(VisibilityChangeType.Instant, VisibilityChangeType.Regular,
            new[] { "show TestOtherView", "newViewShown" })]
        [TestCase(VisibilityChangeType.Instant, VisibilityChangeType.Instant,
            new[] { "show instant TestOtherView", "newViewShown" })]
        public void ShowViewAsyncFiresCallbacksInTheOldOrder(VisibilityChangeType hideType, VisibilityChangeType showType,
            string[] expected)
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>());
            var main = UIManager.Instance.GetView<TestMainView>();
            var other = UIManager.Instance.GetView<TestOtherView>();
            TestViewBase.Log.Clear();
            var errors = 0;

            UIManager.Instance.ShowViewAsync<TestOtherView>(hideType, showType,
                activeViewHidden: () => TestViewBase.Log.Add("activeViewHidden"),
                newViewShown: () => TestViewBase.Log.Add("newViewShown"),
                onError: () => errors++);

            CollectionAssert.AreEqual(expected, TestViewBase.Log);
            Assert.AreEqual(0, errors);
            Assert.IsFalse(main.IsVisible());
            Assert.IsTrue(other.IsVisible());
            Assert.AreSame(main, UIManager.Instance.PreviousMainView);
            Assert.IsTrue(UIManager.Instance.CanBeShown);
        }

        [Test]
        public void TheNewViewWaitsForTheActiveViewToFinishHiding()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>());
            var main = UIManager.Instance.GetView<TestMainView>();
            var other = UIManager.Instance.GetView<TestOtherView>();
            main.HoldHide = true;
            other.HoldShow = true;
            TestViewBase.Log.Clear();

            UIManager.Instance.ShowViewAsync<TestOtherView>(
                activeViewHidden: () => TestViewBase.Log.Add("activeViewHidden"),
                newViewShown: () => TestViewBase.Log.Add("newViewShown"));

            CollectionAssert.AreEqual(new[] { "hide TestMainView" }, TestViewBase.Log);
            Assert.IsFalse(UIManager.Instance.CanBeShown, "No other view can be shown while one is switching");

            main.CompleteHide();
            CollectionAssert.AreEqual(new[] { "hide TestMainView", "activeViewHidden", "show TestOtherView" },
                TestViewBase.Log);
            Assert.IsFalse(UIManager.Instance.CanBeShown);

            other.CompleteShow();
            CollectionAssert.AreEqual(new[] { "hide TestMainView", "activeViewHidden", "show TestOtherView", "newViewShown" },
                TestViewBase.Log);
            Assert.IsTrue(UIManager.Instance.CanBeShown);
        }

        [Test]
        public void ShowingTheActiveViewAgainDoesNothing()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            TestViewBase.Log.Clear();
            var called = false;
            LogAssert.Expect(LogType.Warning, "View of type TestMainView is already active on layer Main");

            UIManager.Instance.ShowViewAsync<TestMainView>(newViewShown: () => called = true);

            Assert.IsFalse(called);
            Assert.IsEmpty(TestViewBase.Log);
        }

        [Test]
        public void ShowingOnAnEmptyLayerShowsWithoutHiding()
        {
            Install(null, Prefab<TestMainView>(), Prefab<TestOtherView>());
            TestViewBase.Log.Clear();
            var shown = false;

            UIManager.Instance.ShowViewAsync<TestMainView>(newViewShown: () => shown = true);

            Assert.IsTrue(shown);
            CollectionAssert.AreEqual(new[] { "show TestMainView" }, TestViewBase.Log);
            Assert.IsNull(UIManager.Instance.PreviousMainView);
        }

        [Test]
        public void ViewVisibilityChangedIsRaisedForShownAndHiddenViews()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>());
            var events = new List<string>();
            UIManager.Instance.ViewVisibilityChanged += (sender, args) =>
                events.Add($"{sender.GetType().Name} {args.IsVisible}");

            UIManager.Instance.ShowViewAsync<TestOtherView>();

            CollectionAssert.AreEqual(new[] { "TestMainView False", "TestOtherView True" }, events);
        }

        [Test]
        public void ExecuteWhenCanBeShownRunsAtOnceWhenIdle()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var ran = false;

            UIManager.Instance.ExecuteWhenCanBeShown(() => ran = true);

            Assert.IsTrue(ran);
        }

        #endregion

        #region Layers

        [Test]
        public void PopupsShowOnTopOfTheMainViewWithoutHidingIt()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestPopupView>());
            var main = UIManager.Instance.GetView<TestMainView>();
            var popup = UIManager.Instance.GetView<TestPopupView>();
            var shown = false;

            UIManager.Instance.ShowViewAsPopupAsync<TestPopupView>(onShown: () => shown = true);

            Assert.IsTrue(shown);
            Assert.IsTrue(main.IsVisible());
            Assert.IsTrue(popup.IsVisible());
            Assert.AreSame(popup, _service.GetCurrent(ViewLayer.Popup));
        }

        [Test]
        public void ShowingAMainViewHidesPopupsAboveIt()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>(), Prefab<TestPopupView>());
            var popup = UIManager.Instance.GetView<TestPopupView>();
            UIManager.Instance.ShowViewAsPopupAsync<TestPopupView>();
            Assert.IsTrue(popup.IsVisible());

            UIManager.Instance.ShowViewAsync<TestOtherView>();

            Assert.IsFalse(popup.IsVisible());
            Assert.IsNull(_service.GetCurrent(ViewLayer.Popup));
            Assert.IsTrue(UIManager.Instance.GetView<TestOtherView>().IsVisible());
        }

        [Test]
        public void APopupStillHidingItselfDoesNotBlockTheNextShow()
        {
            // HellTower: a popup closed by its own button is invisible during its hide animation but still the current
            // view of its layer. The old early return left CanBeShown false forever.
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>(), Prefab<TestPopupView>());
            var popup = UIManager.Instance.GetView<TestPopupView>();
            UIManager.Instance.ShowViewAsPopupAsync<TestPopupView>();
            popup.HoldHide = true;
            popup.InvisibleWhileHiding = true;
            popup.CloseItself();
            Assert.AreSame(popup, _service.GetCurrent(ViewLayer.Popup), "Still current until its hide finishes");
            var shown = false;

            UIManager.Instance.ShowViewAsync<TestOtherView>(newViewShown: () => shown = true);

            Assert.IsTrue(shown);
            Assert.IsTrue(UIManager.Instance.GetView<TestOtherView>().IsVisible());
            Assert.IsTrue(UIManager.Instance.CanBeShown);

            popup.CompleteHide();
            Assert.IsNull(_service.GetCurrent(ViewLayer.Popup));
            Assert.IsTrue(UIManager.Instance.CanBeShown);
        }

        [Test]
        public void ShowingAPopupDoesNotHideTheLayersBelow()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestHudView>(), Prefab<TestPopupView>());
            UIManager.Instance.ShowViewAsync<TestHudView>(layer: UILayer.Custom1);

            UIManager.Instance.ShowViewAsPopupAsync<TestPopupView>();

            Assert.IsTrue(UIManager.Instance.GetView<TestMainView>().IsVisible());
            Assert.IsTrue(UIManager.Instance.GetView<TestHudView>().IsVisible());
            Assert.IsTrue(UIManager.Instance.GetView<TestPopupView>().IsVisible());
        }

        [Test]
        public void CustomLayersKeepTheOldOrder()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());

            var layers = _service.Layers;
            Assert.AreEqual(new[] { "Default", "Custom1", "Custom2", "Popup", "Custom3", "Custom4" }, LayerNames(layers));
            var legacyOrder = new[] { UILayer.Main, UILayer.Custom1, UILayer.Custom2, UILayer.Popups, UILayer.Custom3, UILayer.Custom4 };
            for (int i = 0; i < legacyOrder.Length; i++)
                Assert.AreEqual(i, layers.IndexOf(ViewLayer.FromLegacy(legacyOrder[i])), legacyOrder[i].ToString());
            for (int i = 1; i < legacyOrder.Length; i++)
                Assert.Greater(layers.GetBaseSortingOrder(ViewLayer.FromLegacy(legacyOrder[i])),
                    layers.GetBaseSortingOrder(ViewLayer.FromLegacy(legacyOrder[i - 1])));
        }

        [Test]
        public void ViewsOnEveryLegacyLayerCanBeShownAndHideLikeBefore()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>(), Prefab<TestHudView>(),
                Prefab<TestPopupView>(), Prefab<TestLoadingView>(), Prefab<TestStatefulView>());
            var ui = UIManager.Instance;

            ui.ShowViewAsync<TestStatefulView>(layer: UILayer.Custom4);
            ui.ShowViewAsync<TestLoadingView>(layer: UILayer.Custom3);
            ui.ShowViewAsync<TestPopupView>(layer: UILayer.Popups);
            ui.ShowViewAsync<TestHudView>(layer: UILayer.Custom2);
            ui.ShowViewAsync<TestOtherView>(layer: UILayer.Custom1);

            Assert.AreSame(ui.GetView<TestStatefulView>(), _service.GetCurrent(ViewLayer.FromLegacy(UILayer.Custom4)));
            Assert.AreSame(ui.GetView<TestLoadingView>(), _service.GetCurrent(ViewLayer.FromLegacy(UILayer.Custom3)));
            Assert.AreSame(ui.GetView<TestPopupView>(), _service.GetCurrent(ViewLayer.Popup));
            Assert.AreSame(ui.GetView<TestHudView>(), _service.GetCurrent(ViewLayer.FromLegacy(UILayer.Custom2)));
            Assert.AreSame(ui.GetView<TestOtherView>(), _service.GetCurrent(ViewLayer.FromLegacy(UILayer.Custom1)));
            Assert.AreSame(ui.GetView<TestMainView>(), _service.GetCurrent(ViewLayer.Default));
            Assert.IsTrue(ui.GetView<TestMainView>().IsVisible(), "Empty layers above never hide the main view");
        }

        [Test]
        public void LegacyViewsKeepTheSortingOrderOfTheirPrefab()
        {
            var main = Prefab<TestMainView>();
            main.GetComponent<Canvas>().sortingOrder = 7;
            var popup = Prefab<TestPopupView>();
            popup.GetComponent<Canvas>().sortingOrder = 250;
            Install(typeof(TestMainView), main, popup);

            UIManager.Instance.ShowViewAsPopupAsync<TestPopupView>();

            Assert.AreEqual(7, SortingOrder<TestMainView>());
            Assert.AreEqual(250, SortingOrder<TestPopupView>(), "Not clamped into the layer's band");
        }

        [Test]
        public void ShowingOnACustomLayerHidesTheLayersAboveAndKeepsTheOnesBelow()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>(), Prefab<TestOtherView>(), Prefab<TestHudView>(),
                Prefab<TestPopupView>(), Prefab<TestLoadingView>());
            var ui = UIManager.Instance;
            ui.ShowViewAsync<TestOtherView>(layer: UILayer.Custom1);
            ui.ShowViewAsync<TestHudView>(layer: UILayer.Custom2);
            ui.ShowViewAsync<TestPopupView>(layer: UILayer.Popups);
            Assert.IsTrue(ui.GetView<TestPopupView>().IsVisible(), "A view on an empty layer doesn't hide anything");

            ui.ShowViewAsync<TestLoadingView>(layer: UILayer.Custom1); // replaces the Custom1 view

            Assert.IsTrue(ui.GetView<TestMainView>().IsVisible(), "Main is below Custom1");
            Assert.IsFalse(ui.GetView<TestOtherView>().IsVisible(), "It was replaced");
            Assert.IsFalse(ui.GetView<TestHudView>().IsVisible(), "Custom2 is above Custom1");
            Assert.IsFalse(ui.GetView<TestPopupView>().IsVisible(), "Popups is above Custom1");
            Assert.IsTrue(ui.GetView<TestLoadingView>().IsVisible());
        }

        [Test]
        public void LegacyLayersAreAddedInTheOldOrderWithoutChangingTheAsset()
        {
            var custom = new UILayerDefinition("my-hud", "HUD");
            var settings = Track(UILayerSettings.Create(50, new UILayerDefinition(ViewLayer.DefaultId, "Default", true),
                custom, new UILayerDefinition(ViewLayer.PopupId, "Popup")));
            Assert.IsFalse(settings.HasLegacyLayers);

            var copy = Track(settings.CreateWithLegacyLayers());

            Assert.IsTrue(copy.HasLegacyLayers);
            Assert.IsFalse(settings.HasLegacyLayers);
            Assert.AreEqual(50, copy.BandSize);
            Assert.AreEqual(new[] { "Default", "HUD", "Custom1", "Custom2", "Popup", "Custom3", "Custom4" }, LayerNames(copy));
            Assert.AreEqual(1, copy.IndexOf(new ViewLayer("my-hud", "HUD")));
        }

        [Test]
        public void MapsEachLegacyLayerToALayerWithAStableId()
        {
            Assert.AreEqual(ViewLayer.Default, ViewLayer.FromLegacy(UILayer.Main));
            Assert.AreEqual(ViewLayer.Popup, ViewLayer.FromLegacy(UILayer.Popups));
            Assert.AreEqual("Custom1", ViewLayer.FromLegacy(UILayer.Custom1).Id);
            Assert.AreEqual("Custom4", ViewLayer.FromLegacy(UILayer.Custom4).Id);
        }

        #endregion

        #region Errors and registration

        [Test]
        public void ShowingAnUnknownViewCallsOnError()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var errors = 0;
            var shown = false;
            LogAssert.Expect(LogType.Error,
                "Failed to show new view! View of type TestOtherView is not registered!\nSupplied multipleInstanceId: null");

            UIManager.Instance.ShowViewAsync<TestOtherView>(newViewShown: () => shown = true, onError: () => errors++);

            Assert.AreEqual(1, errors);
            Assert.IsFalse(shown);
            Assert.IsTrue(UIManager.Instance.GetView<TestMainView>().IsVisible(), "Nothing changed");
            Assert.IsTrue(UIManager.Instance.CanBeShown);
        }

        [Test]
        public void AMultiInstanceViewNeedsAnId()
        {
            var first = Prefab<TestMultiView>();
            first.GetComponent<TestMultiView>().Id = 1;
            var second = Prefab<TestMultiView>();
            second.GetComponent<TestMultiView>().Id = 2;
            Install(null, first, second);
            var errors = 0;
            LogAssert.Expect(LogType.Error, "Failed to get view of type TestMultiView! No view id supplied!");
            LogAssert.Expect(LogType.Error,
                "Failed to show new view! View of type TestMultiView is not registered!\nSupplied multipleInstanceId: null");

            UIManager.Instance.ShowViewAsync<TestMultiView>(onError: () => errors++);
            Assert.AreEqual(1, errors);

            UIManager.Instance.ShowViewAsync<TestMultiView>(multipleViewInstanceId: 2);

            Assert.IsFalse(UIManager.Instance.GetView<TestMultiView>(1).IsVisible());
            Assert.IsTrue(UIManager.Instance.GetView<TestMultiView>(2).IsVisible());
            Assert.AreEqual(2, UIManager.Instance.GetView<TestMultiView>(2).Id);
        }

        [Test]
        public void ASceneViewThatRegistersItselfCanBeShownAndHidesTheActiveOne()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var sceneView = Track(new GameObject("Scene view", typeof(Canvas))).AddComponent<TestHudView>();
            var main = UIManager.Instance.GetView<TestMainView>();

            UIManager.Instance.RegisterView(sceneView);
            UIManager.Instance.ShowViewAsync<TestHudView>();

            Assert.AreSame(sceneView, UIManager.Instance.GetView<TestHudView>());
            Assert.IsTrue(sceneView.IsVisible());
            Assert.IsFalse(main.IsVisible());
            Assert.AreSame(main, UIManager.Instance.PreviousMainView);
            Assert.IsNotNull(sceneView, "The service doesn't destroy scene views");
        }

        [Test]
        public void ASceneViewCanBeUnregistered()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var sceneView = Track(new GameObject("Scene view", typeof(Canvas))).AddComponent<TestHudView>();
            UIManager.Instance.RegisterView(sceneView);

            UIManager.Instance.UnRegisterView(sceneView);

            Assert.IsNull(UIManager.Instance.GetView<TestHudView>());
            LogAssert.Expect(LogType.Error, "Failed to show new view! View of type TestHudView is not registered!\nSupplied multipleInstanceId: null");
            UIManager.Instance.ShowViewAsync<TestHudView>();
        }

        [Test]
        public void RegisteringTheSameViewTypeTwiceIsAnError()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var duplicate = Track(new GameObject("Duplicate", typeof(Canvas))).AddComponent<TestMainView>();
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(
                @"Failed to register view Duplicate\(TestMainView\) as regular!\nInstance with such id already exists: .*"));

            UIManager.Instance.RegisterView(duplicate);
        }

        [Test]
        public void AManagerPlacedInASceneWorksWithoutAnInstaller()
        {
            var managerObject = Track(new GameObject("UI"));
            _manager = managerObject.AddComponent<UIManager>();
            var first = Track(new GameObject("First", typeof(Canvas))).AddComponent<TestMainView>();
            var second = Track(new GameObject("Second", typeof(Canvas))).AddComponent<TestOtherView>();
            _manager.RegisterView(first);
            _manager.RegisterView(second);
            _manager.ShowViewAsync<TestMainView>();
            Assert.IsTrue(first.IsVisible());
            var shown = false;

            _manager.ShowViewAsync<TestOtherView>(newViewShown: () => shown = true);

            Assert.IsTrue(shown);
            Assert.IsTrue(second.IsVisible());
            Assert.IsFalse(first.IsVisible());
        }

        [Test]
        public void ASceneCanvasViewRegistersWithTheManagerWhenItWakesUp()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var sceneView = Track(new GameObject("Scene canvas view", typeof(Canvas))).AddComponent<TestCanvasView>();

            typeof(ViewBases.UICanvasView).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(sceneView, null);

            Assert.AreSame(sceneView, UIManager.Instance.GetView<TestCanvasView>());
            UIManager.Instance.ShowViewAsync<TestCanvasView>();
            Assert.IsTrue(sceneView.IsVisible());
        }

        [Test]
        public void ACanvasViewMadeByTheServiceDoesNotRegisterWithTheManager()
        {
            Install(typeof(TestMainView), Prefab<TestMainView>());
            var made = Track(new GameObject("Made by the service", typeof(Canvas)));
            made.transform.SetParent(_service.Root, false);
            var view = made.AddComponent<TestCanvasView>();

            typeof(ViewBases.UICanvasView).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(view, null);

            Assert.IsNull(UIManager.Instance.GetView<TestCanvasView>());
        }

        #endregion

        #region Overrides

        [Test]
        public void OverrideSelectionPicksTheFirstUsableOverrideAndReplacesPrefabsByViewType()
        {
            var baseMain = Prefab<TestMainView>("base");
            var baseOther = Prefab<TestOtherView>("base");
            var overrideMain = Prefab<TestMainView>("tablet");
            var skipped = Prefab<TestOtherView>("skipped");
            var unusable = Track(ScriptableObject.CreateInstance<TestViewCollectionOverride>());
            unusable.SetPrefabs(skipped);
            var usable = Track(ScriptableObject.CreateInstance<TestViewCollectionOverride>());
            usable.Usable = true;
            usable.SetPrefabs(overrideMain);
            var alsoUsable = Track(ScriptableObject.CreateInstance<TestViewCollectionOverride>());
            alsoUsable.Usable = true;
            alsoUsable.SetPrefabs(skipped);

            var result = UIInstaller.SelectViewPrefabs(new[] { baseMain, baseOther },
                new UIViewCollectionOverrideBase[] { unusable, usable, alsoUsable });

            Assert.AreEqual(new[] { overrideMain, baseOther }, result);
        }

        [Test]
        public void OverrideSelectionKeepsTheBasePrefabsWhenNoOverrideIsUsable()
        {
            var baseMain = Prefab<TestMainView>("base");
            var unusable = Track(ScriptableObject.CreateInstance<TestViewCollectionOverride>());
            unusable.SetPrefabs(Prefab<TestMainView>("other"));
            var basePrefabs = new[] { baseMain };

            var result = UIInstaller.SelectViewPrefabs(basePrefabs, new UIViewCollectionOverrideBase[] { unusable });

            Assert.AreSame(basePrefabs, result);
        }

        [Test]
        public void OverridesMatchMultiInstanceViewsById()
        {
            var base1 = Prefab<TestMultiView>("base 1");
            base1.GetComponent<TestMultiView>().Id = 1;
            var base2 = Prefab<TestMultiView>("base 2");
            base2.GetComponent<TestMultiView>().Id = 2;
            var over2 = Prefab<TestMultiView>("override 2");
            over2.GetComponent<TestMultiView>().Id = 2;
            var overrideAsset = Track(ScriptableObject.CreateInstance<TestViewCollectionOverride>());
            overrideAsset.Usable = true;
            overrideAsset.SetPrefabs(over2);

            var result = UIInstaller.SelectViewPrefabs(new[] { base1, base2 }, new UIViewCollectionOverrideBase[] { overrideAsset });

            Assert.AreEqual(new[] { base1, over2 }, result);
        }

        [Test]
        public void TheLegacyScopeUsesThePrefabsTheSelectionPicked()
        {
            var baseMain = Prefab<TestMainView>("base");
            var overrideMain = Prefab<TestMainView>("override");
            var overrideAsset = Track(ScriptableObject.CreateInstance<TestViewCollectionOverride>());
            overrideAsset.Usable = true;
            overrideAsset.SetPrefabs(overrideMain);
            var selected = UIInstaller.SelectViewPrefabs(new[] { baseMain }, new UIViewCollectionOverrideBase[] { overrideAsset });

            Install(typeof(TestMainView), selected);

            var main = UIManager.Instance.GetView<TestMainView>();
            Assert.AreEqual("override", main.Marker);
            Assert.AreSame(overrideMain, _service.Legacy.Entries[0].Variants[0].DirectPrefab);
        }

        #endregion

        #region Helpers

        private void Install(Type startViewType, params GameObject[] prefabs)
        {
            _manager = LegacyUi.Install(_container, startViewType, prefabs, null, null);
            _container.ResolveRoots();
            _service = _container.Resolve<ViewService>();
        }

        private GameObject Prefab<T>(string marker = null) where T : Component
        {
            var prefab = Track(new GameObject(typeof(T).Name, typeof(Canvas)));
            var view = prefab.AddComponent<T>();
            if (view is TestViewBase testView)
                testView.Marker = marker;
            return prefab;
        }

        private int SortingOrder<T>() where T : Component =>
            UIManager.Instance.GetView(typeof(T)).GameObject.GetComponent<Canvas>().sortingOrder;

        private static string[] LayerNames(UILayerSettings settings)
        {
            var names = new List<string>();
            foreach (var layer in settings.Layers)
                names.Add(layer.Name);
            return names.ToArray();
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }

        #endregion
    }
}
