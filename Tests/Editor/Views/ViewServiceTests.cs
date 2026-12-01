using System;
using System.Collections.Generic;
using System.Linq;
using Core.Content;
using Core.States;
using Core.Utilities;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Zenject;
using Object = UnityEngine.Object;

namespace UI.Editor.Tests.Views
{
    /// <summary>
    /// The view service with fakes for loading (no content build) and instantiation (synchronous), so every request
    /// finishes synchronously unless a test holds a view's show.
    /// </summary>
    public class ViewServiceTests
    {
        private readonly List<Object> _created = new();
        private FakeViewContentBackend _backend;
        private SyncViewInstantiator _instantiator;
        private FakeLayoutService _layout;
        private DiContainer _global;
        private ContentScope _globalContent;
        private UILayerSettings _layers;
        private ViewService _service;
        private GameStateMachine _machine;

        [SetUp]
        public void SetUp()
        {
            TestViewBase.Log.Clear();
            _backend = new FakeViewContentBackend();
            _instantiator = new SyncViewInstantiator();
            _layout = new FakeLayoutService(1920, 1080, PlatformSpecification.Windows);
            _global = new DiContainer();
            _globalContent = new ContentScope(ContentScope.GlobalId, _backend);
            _layers = Track(UILayerSettings.CreateDefault());
        }

        [TearDown]
        public void TearDown()
        {
            _machine?.Dispose();
            _machine = null;
            _service?.Dispose();
            _service = null;
            _globalContent.Dispose();
            foreach (var created in _created)
            {
                if (created != null)
                    Object.DestroyImmediate(created);
            }

            _created.Clear();
        }

        #region Showing and queueing

        [Test]
        public void ShowLoadsInstantiatesInjectsAndShowsUnderAPlainRoot()
        {
            var prefab = Prefab<TestMainView>();
            CreateService(Entry<TestMainView>(ViewLayer.Default, prefab));

            var view = Done(_service.Show<TestMainView>());

            Assert.IsNotNull(view);
            Assert.IsTrue(view.IsVisible());
            Assert.AreEqual(1, _backend.Loads.Count);
            Assert.IsNull(_service.Root.GetComponent<Canvas>(), "The UI root must have no Canvas");
            Assert.IsNull(view.transform.parent.GetComponentInParent<Canvas>(), "View canvases must stay root canvases");
            Assert.IsTrue(view.transform.IsChildOf(_service.Root));
            Assert.IsTrue(_service.TryGet<TestMainView>(out var found));
            Assert.AreSame(view, found);
            Assert.AreSame(view, _service.GetCurrent(ViewLayer.Default));
        }

        [Test]
        public void RequestsOnALayerRunInOrderAndOtherLayersDontWait()
        {
            _layers = Track(UILayerSettings.Create(100,
                new UILayerDefinition(ViewLayer.DefaultId, "Default"),
                new UILayerDefinition(ViewLayer.PopupId, "Popup")));
            CreateService(
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()),
                Entry<TestPopupView>(ViewLayer.Popup, Prefab<TestPopupView>()));
            Done(_service.Warm<TestMainView>());
            _service.TryGet<TestMainView>(out var main);
            main.HoldShow = true;

            var showMain = _service.Show<TestMainView>();
            var showOther = _service.Show<TestOtherView>();
            var showPopup = _service.Show<TestPopupView>();

            Assert.AreEqual(UniTaskStatus.Pending, showMain.Status);
            Assert.AreEqual(UniTaskStatus.Pending, showOther.Status, "Other must wait for Main on the same layer");
            Assert.IsFalse(TestViewBase.Log.Contains("show TestOtherView"));
            Assert.AreEqual(UniTaskStatus.Succeeded, showPopup.Status, "Another layer must not wait");

            main.CompleteShow();

            Done(showMain);
            var other = Done(showOther);
            Assert.IsTrue(other.IsVisible());
            Assert.IsFalse(main.IsVisible());
            CollectionAssert.AreEqual(new[]
            {
                "show TestMainView",
                "show TestPopupView",
                "hide TestMainView",
                "show TestOtherView",
            }, TestViewBase.Log);
        }

        [Test]
        public void ARequestCancelledWhileQueuedIsDropped()
        {
            CreateService(
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()),
                Entry<TestHudView>(ViewLayer.Default, Prefab<TestHudView>()));
            Done(_service.Warm<TestMainView>());
            _service.TryGet<TestMainView>(out var main);
            main.HoldShow = true;
            var cts = new System.Threading.CancellationTokenSource();

            var showMain = _service.Show<TestMainView>();
            var showOther = _service.Show<TestOtherView>(ct: cts.Token);
            var showHud = _service.Show<TestHudView>();
            cts.Cancel();

            Assert.AreEqual(UniTaskStatus.Canceled, showOther.Status);
            Assert.AreEqual(UniTaskStatus.Pending, showHud.Status, "The next request still waits for Main");
            main.CompleteShow();
            Done(showMain);
            Assert.IsTrue(Done(showHud).IsVisible());
            Assert.IsFalse(TestViewBase.Log.Contains("show TestOtherView"));
        }

        [Test]
        public void ShowingOnALayerThatHidesTheLayersAboveHidesTheirViews()
        {
            CreateService(
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestPopupView>(ViewLayer.Popup, Prefab<TestPopupView>()));
            var popup = Done(_service.Show<TestPopupView>());

            Done(_service.Show<TestMainView>());

            Assert.IsFalse(popup.IsVisible());
            Assert.IsNull(_service.GetCurrent(ViewLayer.Popup));
        }

        [Test]
        public void AViewThatHidesItselfLeavesItsLayer()
        {
            CreateService(Entry<TestPopupView>(ViewLayer.Popup, Prefab<TestPopupView>()));
            var popup = Done(_service.Show<TestPopupView>());
            var events = new List<bool>();
            _service.VisibilityChanged += (_, visible) => events.Add(visible);

            popup.CloseItself();

            Assert.IsNull(_service.GetCurrent(ViewLayer.Popup));
            CollectionAssert.AreEqual(new[] { false }, events);
        }

        [Test]
        public void BindableViewsGetTheDataTheyAreShownWith()
        {
            CreateService(Entry<TestBindableView>(ViewLayer.Default, Prefab<TestBindableView>()));
            var data = new TestData("a");

            var view = Done(_service.Show<TestBindableView>(data));

            Assert.AreSame(data, view.Bound);
            Assert.AreSame(data, view.LastData);
            var again = new TestData("b");
            Done(_service.Show<TestBindableView>(again));
            Assert.AreSame(again, view.Bound, "Showing a shown view again binds the new data");
            Assert.AreEqual(2, view.BindCount);
        }

        [Test]
        public void ShowingAnUnknownViewFails()
        {
            CreateService();

            var show = _service.Show<TestHudView>();

            Assert.AreEqual(UniTaskStatus.Faulted, show.Status);
            Assert.Throws<InvalidOperationException>(() => show.GetAwaiter().GetResult());
            Assert.IsFalse(_service.IsRegistered(typeof(TestHudView)));
        }

        #endregion

        #region Back-stack

        [Test]
        public void BackShowsThePreviousViewOfTheLayerWithItsData()
        {
            CreateService(
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()));
            var data = new TestData("main");
            var main = Done(_service.Show<TestMainView>(data));
            var other = Done(_service.Show<TestOtherView>());

            Assert.IsTrue(Done(_service.Back()));

            Assert.IsTrue(main.IsVisible());
            Assert.IsFalse(other.IsVisible());
            Assert.AreSame(data, main.LastData);
            Assert.IsFalse(Done(_service.Back()), "Nothing is left on the back-stack");
            Assert.IsTrue(main.IsVisible());
        }

        [Test]
        public void SkipBackStackLeavesTheReplacedViewOut()
        {
            CreateService(
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()));
            Done(_service.Show<TestMainView>());
            Done(_service.Show<TestOtherView>(options: new ShowOptions { SkipBackStack = true }));

            Assert.IsFalse(Done(_service.Back()));
        }

        [Test]
        public void BackStacksArePerLayer()
        {
            CreateService(
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()),
                Entry<TestPopupView>(ViewLayer.Popup, Prefab<TestPopupView>()));
            Done(_service.Show<TestMainView>());
            Done(_service.Show<TestOtherView>());
            Done(_service.Show<TestPopupView>());

            Assert.IsFalse(Done(_service.Back(ViewLayer.Popup)));
            Assert.IsTrue(Done(_service.Back(ViewLayer.Default)));
        }

        #endregion

        #region States

        [Test]
        public void ViewsAreLookedUpInTheStateFirstThenGlobal()
        {
            CreateService(Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>("global")));
            var a = State("A", Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>("state")));
            var b = State("B");
            CreateMachine(a, b);

            Go(a);
            Assert.AreEqual("state", Done(_service.Show<TestMainView>()).Marker);

            Go(b);
            Assert.AreEqual("global", Done(_service.Show<TestMainView>()).Marker);
        }

        [Test]
        public void AStateEntryShadowsAnInstantiatedGlobalView()
        {
            CreateService(Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>("global")));
            Done(_service.Warm<TestMainView>());
            var a = State("A", Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>("state")));
            CreateMachine(a);

            Go(a);

            Assert.IsFalse(_service.TryGet<TestMainView>(out _), "The state's own entry is not instantiated yet");
            Assert.AreEqual("state", Done(_service.Show<TestMainView>()).Marker);
        }

        [Test]
        public void LeavingAStateReleasesItsViewsAndPrefabs()
        {
            CreateService();
            var mainPrefab = Prefab<TestMainView>();
            var otherPrefab = Prefab<TestOtherView>();
            var a = State("A",
                Entry<TestMainView>(ViewLayer.Default, mainPrefab),
                Entry<TestOtherView>(ViewLayer.Popup, otherPrefab));
            var b = State("B");
            CreateMachine(a, b);
            Go(a);
            var context = _machine.CurrentContext;
            var main = Done(_service.Show<TestMainView>());
            Done(_service.Warm<TestOtherView>());
            _service.TryGet<TestOtherView>(out var other);
            Assert.AreEqual(1, _backend.HeldCount(mainPrefab));

            Go(b);

            Assert.IsTrue(main == null, "The state's views are destroyed");
            Assert.IsTrue(other == null);
            Assert.AreEqual(0, _backend.HeldCount(mainPrefab), "Prefabs are released");
            Assert.AreEqual(0, _backend.HeldCount(otherPrefab));
            Assert.IsNull(_service.GetRegistry(context));
            Assert.IsFalse(_service.TryGet<TestMainView>(out _));
            Assert.IsNull(_service.GetCurrent(ViewLayer.Default));
            Assert.AreEqual(0, _service.GetInstances().Count);
            Assert.IsFalse(ContentScope.Active.Contains(context.Content));
        }

        [Test]
        public void ViewsOfALeftStateAreDroppedFromTheBackStack()
        {
            CreateService(Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()));
            var a = State("A", Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()));
            var b = State("B");
            CreateMachine(a, b);
            Go(a);
            Done(_service.Show<TestMainView>());
            Done(_service.Show<TestOtherView>());

            Go(b);

            Assert.IsFalse(Done(_service.Back()));
        }

        [Test]
        public void PreloadViewsAreInstantiatedHiddenDuringTheTransition()
        {
            CreateService();
            var a = State("A",
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()).WithLoad(ViewLoadPolicy.Preload),
                Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()));
            CreateMachine(a);

            Go(a);

            Assert.IsTrue(_service.TryGet<TestMainView>(out var main));
            Assert.IsFalse(main.IsVisible());
            Assert.IsFalse(_service.TryGet<TestOtherView>(out _), "Lazy views wait for their first Show");
        }

        [Test]
        public void TransitionAndEntryViewsArePresented()
        {
            CreateService(Entry<TestLoadingView>(ViewLayer.Popup, Prefab<TestLoadingView>()));
            var a = State("A", Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()))
                .WithEntryView(typeof(TestMainView));
            CreateMachine(a);
            _machine.Config.WithDefaultTransitionView(typeof(TestLoadingView));

            Go(a);

            Assert.IsTrue(_service.TryGet<TestLoadingView>(out var loading));
            Assert.IsTrue(_service.TryGet<TestMainView>(out var main));
            Assert.IsFalse(loading.IsVisible());
            Assert.IsTrue(main.IsVisible());
            Assert.AreEqual(1f, loading.Progress);
            Assert.IsInstanceOf<StateTransitionViewData>(loading.LastData);
            CollectionAssert.AreEqual(new[]
            {
                "show TestLoadingView",
                "show TestMainView",
                "hide TestLoadingView",
            }, TestViewBase.Log, "Showing the entry view (Default hides the layers above) must not hide the transition view");
        }

        #endregion

        #region Memory

        [Test]
        public void DestroyOnHideReleasesTheInstanceAndItsPrefab()
        {
            var prefab = Prefab<TestOtherView>();
            CreateService(Entry<TestOtherView>(ViewLayer.Default, prefab).WithKeep(ViewKeepPolicy.DestroyOnHide));
            var view = Done(_service.Show<TestOtherView>());

            Done(_service.Hide<TestOtherView>());

            Assert.IsTrue(view == null);
            Assert.AreEqual(0, _backend.HeldCount(prefab));
            Assert.IsFalse(_service.TryGet<TestOtherView>(out _));
            Assert.IsNotNull(Done(_service.Show<TestOtherView>()), "It can be shown again");
            Assert.AreEqual(2, _backend.Loads.Count);
        }

        [Test]
        public void MultiInstanceViewsGetTheirIdAndArePooled()
        {
            var prefab = Prefab<TestMultiView>();
            CreateService(Entry<TestMultiView>(ViewLayer.Popup, prefab)
                .WithAnyInstanceId(2).WithKeep(ViewKeepPolicy.DestroyOnHide));

            var first = Done(_service.Show<TestMultiView>(options: ShowOptions.ForInstance(1)));
            Assert.AreEqual(1, first.Id);
            var second = Done(_service.Show<TestMultiView>(options: ShowOptions.ForInstance(2)));
            Assert.AreNotSame(first, second);
            Assert.IsFalse(_service.TryGet<TestMultiView>(out _, 1), "Instance 1 was hidden and went to the pool");

            var third = Done(_service.Show<TestMultiView>(options: ShowOptions.ForInstance(3)));

            Assert.AreSame(first, third, "The pooled instance is reused");
            Assert.AreEqual(3, third.Id);
            Assert.AreEqual(2, _instantiator.Instantiated);
            Assert.IsTrue(_service.TryGet<TestMultiView>(out var found, 3));
            Assert.AreSame(third, found);
        }

        #endregion

        #region Layers and variants

        [Test]
        public void SortingOrderComesFromTheLayerPosition()
        {
            var hud = new UILayerDefinition("hud", "HUD");
            _layers = Track(UILayerSettings.Create(100,
                hud,
                new UILayerDefinition(ViewLayer.DefaultId, "Default"),
                new UILayerDefinition(ViewLayer.PopupId, "Popup")));
            var popupPrefab = Prefab<TestPopupView>();
            popupPrefab.GetComponent<Canvas>().sortingOrder = 5;
            CreateService(
                Entry<TestHudView>(hud.Layer, Prefab<TestHudView>()),
                Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()),
                Entry<TestPopupView>(ViewLayer.Popup, popupPrefab));

            var hudView = Done(_service.Show<TestHudView>());
            var main = Done(_service.Show<TestMainView>());
            var popup = Done(_service.Show<TestPopupView>());

            Assert.AreEqual(0, hudView.GetComponent<Canvas>().sortingOrder);
            Assert.AreEqual(100, main.GetComponent<Canvas>().sortingOrder);
            Assert.AreEqual(205, popup.GetComponent<Canvas>().sortingOrder, "Prefab order is kept inside the band");

            _layers.Move(ViewLayer.Default, 2);

            Assert.AreEqual(200, main.GetComponent<Canvas>().sortingOrder, "Reordering re-sorts live views");
            Assert.AreEqual(105, popup.GetComponent<Canvas>().sortingOrder);
        }

        [Test]
        public void LayerSettingsKeepDefaultAndPopupAndLetThemMove()
        {
            var settings = Track(UILayerSettings.Create(50, new UILayerDefinition("hud", "HUD")));

            Assert.AreEqual(0, settings.IndexOf(ViewLayer.Default), "Default is added when missing");
            Assert.AreEqual(2, settings.IndexOf(ViewLayer.Popup), "Popup is added when missing");
            Assert.IsTrue(settings.Move(ViewLayer.Popup, 0));
            Assert.IsTrue(settings.Move(ViewLayer.Default, 2));

            Assert.AreEqual(0, settings.GetBaseSortingOrder(ViewLayer.Popup));
            Assert.AreEqual(50, settings.GetBaseSortingOrder(new ViewLayer("hud", "HUD")));
            Assert.AreEqual(100, settings.GetBaseSortingOrder(default), "default(ViewLayer) is Default");
            Assert.AreEqual(149, settings.GetSortingOrder(ViewLayer.Default, 500), "Order in layer stays in the band");
            Assert.AreEqual(100, settings.GetBaseSortingOrder(new ViewLayer("gone", "Gone")), "Unknown layers use Default");
        }

        [Test]
        public void VariantSelectionTakesTheFirstMatchAndFallsBackToTheLast()
        {
            var variants = new[]
            {
                new ViewVariant(null, PlatformSpecification.GP | PlatformSpecification.IOS, LayoutCondition.Portrait),
                new ViewVariant(null, PlatformSpecification.ALL, LayoutCondition.ShortSideRatio(0.65f, 1f)),
                new ViewVariant(null, PlatformSpecification.UWP),
                new ViewVariant(null),
            };
            var phonePortrait = FakeLayoutService.Layout(1080, 1920, PlatformSpecification.GP);
            var phoneLandscape = FakeLayoutService.Layout(1920, 1080, PlatformSpecification.GP);
            var tablet = FakeLayoutService.Layout(2048, 1536, PlatformSpecification.IOS);
            var tabletPortrait = FakeLayoutService.Layout(1536, 2048, PlatformSpecification.IOS);
            var uwp = FakeLayoutService.Layout(1920, 1080, PlatformSpecification.UWP);
            var steam = FakeLayoutService.Layout(1920, 1080, PlatformSpecification.Windows);

            Assert.AreEqual(0, ViewVariantSelector.Select(variants, phonePortrait));
            Assert.AreEqual(3, ViewVariantSelector.Select(variants, phoneLandscape));
            Assert.AreEqual(1, ViewVariantSelector.Select(variants, tablet));
            Assert.AreEqual(0, ViewVariantSelector.Select(variants, tabletPortrait), "First match wins");
            Assert.AreEqual(2, ViewVariantSelector.Select(variants, uwp));
            Assert.AreEqual(3, ViewVariantSelector.Select(variants, steam));
            Assert.AreEqual(-1, ViewVariantSelector.Select(Array.Empty<ViewVariant>(), steam));
        }

        [Test]
        public void VariantConditionsHandleSquareScreensAndUnknownPlatforms()
        {
            var square = FakeLayoutService.Layout(1000, 1000, PlatformSpecification.Windows);
            Assert.IsTrue(LayoutCondition.Portrait.Matches(square));
            Assert.IsTrue(LayoutCondition.Landscape.Matches(square));
            Assert.IsTrue(LayoutCondition.Any.Matches(square));

            var unknown = FakeLayoutService.Layout(1920, 1080, PlatformSpecification.None);
            var variants = new[] { new ViewVariant(null, PlatformSpecification.Windows), new ViewVariant(null), new ViewVariant(null) };
            Assert.AreEqual(1, ViewVariantSelector.Select(variants, unknown), "Unknown platforms only match ALL");
        }

        [Test]
        public void TheServicePicksTheVariantForTheCurrentLayout()
        {
            _layout = new FakeLayoutService(1080, 1920, PlatformSpecification.GP);
            var entry = new ViewEntry(typeof(TestMainView), ViewLayer.Default,
                new ViewVariant(_backend.Register(Prefab<TestMainView>("landscape")), PlatformSpecification.ALL, LayoutCondition.Landscape),
                new ViewVariant(_backend.Register(Prefab<TestMainView>("portrait")), PlatformSpecification.ALL, LayoutCondition.Portrait));
            CreateService(entry);

            var view = Done(_service.Show<TestMainView>());

            Assert.AreEqual("portrait", view.Marker);
            var instance = _service.GetInstances().Single();
            Assert.AreEqual(1, instance.VariantIndex);
            Assert.AreEqual(instance.VariantIndex, ViewVariantSelector.Select(instance.Entry, _service.CurrentLayout));
            _layout.Set(1920, 1080);
            Assert.AreNotEqual(instance.VariantIndex, ViewVariantSelector.Select(instance.Entry, _service.CurrentLayout),
                "A rebuild can tell that the variant changed");
        }

        #endregion

        #region Rebuild on layout change

        [Test]
        public void AVisibleViewIsRebuiltWithItsDataAndStateAndStaysTheLayersCurrentView()
        {
            var (entry, landscape, portrait) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            CreateService(entry);
            var data = new TestData("a");
            var old = Done(_service.Show<TestStatefulView>(data));
            old.State = "scrolled to 5";
            var sorting = old.GetComponent<Canvas>().sortingOrder;
            var rebuilt = new List<(IView old, IView created)>();
            _service.ViewRebuilt += (o, n) => rebuilt.Add((o, n));
            TestViewBase.Log.Clear();

            _layout.Set(1080, 1920);

            Assert.IsTrue(old == null, "The old instance is destroyed");
            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var view));
            Assert.AreEqual("portrait", view.Marker);
            Assert.IsTrue(view.IsVisible());
            Assert.AreSame(data, view.Bound, "The last data is bound again");
            Assert.AreEqual("scrolled to 5", view.Restored, "Captured state is restored");
            Assert.AreSame(view, _service.GetCurrent(ViewLayer.Default));
            Assert.AreEqual(sorting, view.GetComponent<Canvas>().sortingOrder);
            Assert.AreEqual(1, rebuilt.Count);
            Assert.AreSame(view, rebuilt[0].created);
            CollectionAssert.AreEqual(new[] { "show instant TestStatefulView(portrait)" }, TestViewBase.Log,
                "Swapped instantly, without hiding the old view through IView");
            Assert.AreEqual(0, _backend.HeldCount(landscape));
            Assert.AreEqual(1, _backend.HeldCount(portrait));
            Assert.AreEqual(1, _service.GetInstances().Count);
            Assert.IsFalse(_service.IsRebuilding);
        }

        [Test]
        public void TheOldVariantsPrefabLoadIsReleased()
        {
            var (entry, landscape, portrait) = TwoVariants<TestMainView>(ViewLayer.Default);
            CreateService(entry);
            Done(_service.Show<TestMainView>());
            var firstLoad = _backend.Loads.Single();

            _layout.Set(1080, 1920);

            Assert.AreEqual(1, firstLoad.ReleaseCount);
            Assert.AreEqual(2, _backend.Loads.Count);
            Assert.AreEqual(0, _backend.Loads[1].ReleaseCount);
            Assert.AreEqual(1, _instantiator.Destroyed);
            Assert.AreEqual(0, _backend.HeldCount(landscape));
            Assert.AreEqual(1, _backend.HeldCount(portrait));
        }

        [Test]
        public void AHiddenViewIsDestroyedAndBackRecreatesTheRightVariant()
        {
            var (entry, landscape, _) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            CreateService(entry, Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()));
            var data = new TestData("a");
            var old = Done(_service.Show<TestStatefulView>(data));
            Done(_service.Show<TestOtherView>());
            var rebuilt = 0;
            _service.ViewRebuilt += (_, _) => rebuilt++;

            _layout.Set(1080, 1920);

            Assert.IsTrue(old == null, "The hidden instance is destroyed");
            Assert.IsFalse(_service.TryGet<TestStatefulView>(out _));
            Assert.AreEqual(0, _backend.HeldCount(landscape));
            Assert.AreEqual(0, rebuilt, "Nothing visible was rebuilt");

            Assert.IsTrue(Done(_service.Back()));
            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var view));
            Assert.AreEqual("portrait", view.Marker);
            Assert.AreSame(data, view.Bound);
        }

        [Test]
        public void APreloadViewWithNoVariantForThePlatformIsSkippedAndCannotBeShown()
        {
            // The layout's platform is Windows: a store-only view has no variant here
            var storeOnly = new ViewEntry(typeof(TestHudView), ViewLayer.Default,
                new ViewVariant(_backend.Register(Prefab<TestHudView>()), PlatformSpecification.GP | PlatformSpecification.IOS))
                .WithLoad(ViewLoadPolicy.Preload);
            CreateService(storeOnly, Entry<TestMainView>(ViewLayer.Default, Prefab<TestMainView>()).WithLoad(ViewLoadPolicy.Preload));

            Done(_service.PreloadGlobalAsync());

            Assert.IsTrue(_service.TryGet<TestMainView>(out _), "The other views are still preloaded");
            Assert.IsFalse(_service.TryGet<TestHudView>(out _));
            var show = _service.Show<TestHudView>();
            Assert.AreEqual(UniTaskStatus.Faulted, show.Status);
            Assert.Throws<InvalidOperationException>(() => show.GetAwaiter().GetResult());
        }

        [Test]
        public void AHiddenPreloadViewIsRecreatedHiddenForTheNewLayout()
        {
            var (entry, landscape, portrait) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            CreateService(entry.WithLoad(ViewLoadPolicy.Preload));
            Done(_service.PreloadGlobalAsync());
            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var old));
            var rebuilt = 0;
            _service.ViewRebuilt += (_, _) => rebuilt++;

            _layout.Set(1080, 1920);

            Assert.IsTrue(old == null, "The old instance is destroyed");
            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var view), "A new instance exists without a Show");
            Assert.AreEqual("portrait", view.Marker);
            Assert.IsFalse(view.IsVisible());
            Assert.IsNull(_service.GetCurrent(ViewLayer.Default));
            Assert.AreEqual(0, rebuilt, "Nothing visible was rebuilt");
            Assert.AreEqual(0, _backend.HeldCount(landscape));
            Assert.AreEqual(1, _backend.HeldCount(portrait));
            Assert.AreEqual(1, _service.GetInstances().Count);
            Assert.IsFalse(_service.IsRebuilding);

            Assert.AreSame(view, Done(_service.Show<TestStatefulView>()), "Show uses the re-created instance");
        }

        [Test]
        public void AHiddenPreloadViewOfAStateIsRecreatedAndReleasedWithTheState()
        {
            CreateService();
            var (entry, landscape, portrait) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            var a = State("A", entry.WithLoad(ViewLoadPolicy.Preload));
            var b = State("B");
            CreateMachine(a, b);
            Go(a);

            _layout.Set(1080, 1920);

            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var view));
            Assert.AreEqual("portrait", view.Marker);
            Assert.IsFalse(view.IsVisible());

            Go(b);

            Assert.IsTrue(view == null, "Leaving the state destroys the re-created instance");
            Assert.AreEqual(0, _backend.HeldCount(landscape));
            Assert.AreEqual(0, _backend.HeldCount(portrait));
        }

        [Test]
        public void AViewWhoseVariantDidntChangeIsUntouched()
        {
            var (entry, _, _) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            CreateService(entry, Entry<TestPopupView>(ViewLayer.Popup, Prefab<TestPopupView>()));
            var view = Done(_service.Show<TestStatefulView>(new TestData("a")));
            var popup = Done(_service.Show<TestPopupView>());
            var rebuilt = 0;
            _service.ViewRebuilt += (_, _) => rebuilt++;
            var loads = _backend.Loads.Count;

            _layout.Set(2560, 1440); // still landscape
            _layout.Set(1080, 1920); // the single-variant popup keeps its only variant

            Assert.IsTrue(popup != null);
            Assert.IsTrue(_service.TryGet<TestPopupView>(out var found));
            Assert.AreSame(popup, found);
            Assert.IsTrue(popup.IsVisible());
            Assert.AreEqual(1, rebuilt, "Only the two-variant view is rebuilt, once");
            Assert.AreEqual(loads + 1, _backend.Loads.Count);
            Assert.IsTrue(view == null);
        }

        [Test]
        public void LayoutChangesDuringARebuildAreCoalesced()
        {
            var (entry, landscape, portrait) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            CreateService(entry);
            Done(_service.Show<TestStatefulView>());
            var rebuilt = 0;
            _service.ViewRebuilt += (_, _) => rebuilt++;
            _backend.Hold = true;

            _layout.Set(1080, 1920);
            Assert.IsTrue(_service.IsRebuilding);
            Assert.AreEqual(2, _backend.Loads.Count);
            _layout.Set(1920, 1080);
            _layout.Set(1080, 1920);
            Assert.AreEqual(2, _backend.Loads.Count, "Changes during a rebuild don't start more rebuilds");

            _backend.Loads[1].Finish();

            Assert.IsFalse(_service.IsRebuilding);
            Assert.AreEqual(1, rebuilt);
            Assert.AreEqual(2, _backend.Loads.Count, "The re-evaluation afterwards finds nothing to do");
            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var view));
            Assert.AreEqual("portrait", view.Marker);

            // A layout that moves back while the new variant loads keeps the current instance
            _layout.Set(1920, 1080);
            _layout.Set(1080, 1920);
            _backend.Loads[2].Finish();

            Assert.AreEqual(1, rebuilt);
            Assert.IsTrue(_service.TryGet<TestStatefulView>(out var same));
            Assert.AreSame(view, same);
            Assert.AreEqual(0, _backend.HeldCount(landscape), "The discarded build is released");
            Assert.AreEqual(1, _backend.HeldCount(portrait));
            Assert.AreEqual(1, _service.GetInstances().Count);
        }

        [Test]
        public void ARebuildWaitsForTheLayerQueueAndHoldsIt()
        {
            var (entry, _, _) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            CreateService(entry, Entry<TestOtherView>(ViewLayer.Default, Prefab<TestOtherView>()));
            Done(_service.Warm<TestStatefulView>());
            _service.TryGet<TestStatefulView>(out var old);
            old.HoldShow = true;
            var show = _service.Show<TestStatefulView>();
            var loads = _backend.Loads.Count;

            _layout.Set(1080, 1920);
            Assert.AreEqual(loads, _backend.Loads.Count, "The rebuild waits for the show in flight");

            _backend.Hold = true;
            var showOther = _service.Show<TestOtherView>();
            old.CompleteShow();
            Done(show);

            Assert.AreEqual(loads + 1, _backend.Loads.Count, "The rebuild started after the show");
            Assert.AreEqual(UniTaskStatus.Pending, showOther.Status, "The next request waits for the swap");
            _backend.Loads[loads].Finish();
            Assert.AreEqual(UniTaskStatus.Pending, showOther.Status, "Other's own load is still held");
            foreach (var load in _backend.Loads.Where(l => l.IsDone == false).ToList())
                load.Finish();

            Done(showOther);
            Assert.IsTrue(old == null);
            var showInstant = TestViewBase.Log.IndexOf("show instant TestStatefulView(portrait)");
            Assert.GreaterOrEqual(showInstant, 0);
            Assert.Less(showInstant, TestViewBase.Log.IndexOf("show TestOtherView"));
        }

        [Test]
        public void LeavingAStateDuringARebuildLeaksNothing()
        {
            CreateService();
            var (entry, landscape, portrait) = TwoVariants<TestStatefulView>(ViewLayer.Default);
            var a = State("A", entry);
            var b = State("B");
            CreateMachine(a, b);
            Go(a);
            var context = _machine.CurrentContext;
            var old = Done(_service.Show<TestStatefulView>());
            var instantiated = _instantiator.Instantiated;
            _backend.Hold = true;
            _layout.Set(1080, 1920);
            var pending = _backend.Loads.Last();
            Assert.IsFalse(pending.IsDone);

            Go(b);
            pending.Finish();

            Assert.IsTrue(old == null);
            Assert.AreEqual(instantiated, _instantiator.Instantiated, "The new variant was never instantiated");
            Assert.AreEqual(1, pending.ReleaseCount, "The cancelled load is released when it finishes");
            Assert.AreEqual(0, _backend.HeldCount(landscape));
            Assert.AreEqual(0, _backend.HeldCount(portrait));
            Assert.AreEqual(0, _service.GetInstances().Count);
            Assert.IsFalse(ContentScope.Active.Contains(context.Content));
            Assert.IsFalse(_service.IsRebuilding);
        }

        [Test]
        public void PooledInstancesOfTheOldVariantAreDropped()
        {
            var (entry, landscape, _) = TwoVariants<TestMultiView>(ViewLayer.Popup);
            entry.WithAnyInstanceId(2).WithKeep(ViewKeepPolicy.DestroyOnHide);
            CreateService(entry);
            var first = Done(_service.Show<TestMultiView>(options: ShowOptions.ForInstance(1)));
            var second = Done(_service.Show<TestMultiView>(options: ShowOptions.ForInstance(2)));
            Assert.IsFalse(_service.TryGet<TestMultiView>(out _, 1), "Instance 1 is in the pool");

            _layout.Set(1080, 1920);

            Assert.IsTrue(first == null, "The pooled landscape instance is destroyed");
            Assert.IsTrue(second == null, "The visible one is rebuilt");
            Assert.IsTrue(_service.TryGet<TestMultiView>(out var rebuilt, 2));
            Assert.AreEqual("portrait", rebuilt.Marker);
            Assert.AreEqual(2, rebuilt.Id);
            Assert.AreEqual(0, _backend.HeldCount(landscape));

            var third = Done(_service.Show<TestMultiView>(options: ShowOptions.ForInstance(3)));
            Assert.AreEqual("portrait", third.Marker);
            Assert.AreEqual(3, third.Id);
        }

        /// <summary>An entry with a landscape variant (marker "landscape") and a portrait one ("portrait").</summary>
        private (ViewEntry entry, GameObject landscape, GameObject portrait) TwoVariants<T>(ViewLayer layer)
            where T : Component, IView
        {
            var landscape = Prefab<T>("landscape");
            var portrait = Prefab<T>("portrait");
            var entry = new ViewEntry(typeof(T), layer,
                new ViewVariant(_backend.Register(landscape), PlatformSpecification.ALL, LayoutCondition.Landscape),
                new ViewVariant(_backend.Register(portrait), PlatformSpecification.ALL, LayoutCondition.Portrait));
            return (entry, landscape, portrait);
        }

        #endregion

        #region Canvas view base

        [Test]
        public void CanvasViewsHideByCanvasAndKeepNestedStates()
        {
            var view = Track(new GameObject("Canvas view", typeof(Canvas), typeof(GraphicRaycaster))).AddComponent<TestCanvasView>();
            var nested = new GameObject("Nested", typeof(Canvas), typeof(GraphicRaycaster));
            nested.transform.SetParent(view.transform, false);
            nested.GetComponent<GraphicRaycaster>().enabled = false;
            var root = view.GetComponent<Canvas>();
            var raycaster = view.GetComponent<GraphicRaycaster>();

            view.HideInstant();

            Assert.IsTrue(view.gameObject.activeSelf, "Hiding never deactivates the GameObject");
            Assert.IsFalse(root.enabled);
            Assert.IsFalse(raycaster.enabled);
            Assert.IsFalse(view.IsVisible());

            view.ShowInstant();

            Assert.IsTrue(root.enabled);
            Assert.IsTrue(raycaster.enabled);
            Assert.IsTrue(nested.GetComponent<Canvas>().enabled);
            Assert.IsFalse(nested.GetComponent<GraphicRaycaster>().enabled, "A raycaster that was off stays off");
            Assert.IsTrue(view.IsVisible());

            ICapturableViewState capturable = view;
            view.CapturedState = 42;
            Assert.AreEqual(42, capturable.Capture());
            capturable.Restore("restored");
            Assert.AreEqual("restored", view.RestoredState);
        }

        #endregion

        #region Helpers

        private void CreateService(params ViewEntry[] globalViews)
        {
            _service = new ViewService(_global, new ViewServiceSettings(_layers, globalViews), _globalContent, _layout,
                _instantiator);
            _global.BindInterfacesAndSelfTo<ViewService>().FromInstance(_service);
        }

        private void CreateMachine(params GameStateDefinition[] states)
        {
            foreach (var state in states)
                state.WithTransitions(states.Where(s => s != state).Select(s => new GameStateTransition(s)).ToArray());
            var config = Track(GameStatesConfig.Create(states[0], states));
            _machine = new GameStateMachine(config, _global, _service, null, _backend);
        }

        private GameStateDefinition State(string id, params ViewEntry[] views) =>
            Track(GameStateDefinition.Create(id)).WithModules(new StateViewsModule(views));

        private void Go(GameStateDefinition state)
        {
            var result = Done(_machine.GoTo(state));
            Assert.IsTrue(result.Succeeded, result.ToString());
        }

        private GameObject Prefab<T>(string marker = null) where T : Component
        {
            var prefab = Track(new GameObject(typeof(T).Name, typeof(Canvas)));
            var view = prefab.AddComponent<T>();
            if (view is TestViewBase testView)
                testView.Marker = marker;
            return prefab;
        }

        private ViewEntry Entry<T>(ViewLayer layer, GameObject prefab) where T : IView =>
            new(typeof(T), layer, new ViewVariant(_backend.Register(prefab)));

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }

        private static T Done<T>(UniTask<T> task)
        {
            if (task.Status == UniTaskStatus.Faulted)
                return task.GetAwaiter().GetResult(); // throws the real exception
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status, "The request should have finished synchronously");
            return task.GetAwaiter().GetResult();
        }

        private static void Done(UniTask task)
        {
            if (task.Status == UniTaskStatus.Faulted)
                task.GetAwaiter().GetResult(); // throws the real exception
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status, "The request should have finished synchronously");
            task.GetAwaiter().GetResult();
        }

        #endregion
    }
}
