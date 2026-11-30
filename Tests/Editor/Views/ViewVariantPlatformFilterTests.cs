using System.Collections.Generic;
using System.Linq;
using Core.Utilities;
using NUnit.Framework;
using UI.Editor.Tests.Views;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.AddressableAssets;
using Object = UnityEngine.Object;

namespace UI.Editor.Tests
{
    public class ViewVariantPlatformFilterTests
    {
        private const string Root = "Assets/__ViewFilterTests";

        private const PlatformSpecification Desktop = PlatformSpecification.Windows | PlatformSpecification.Mac;
        private const PlatformSpecification Mobile = PlatformSpecification.IOS | PlatformSpecification.GP | PlatformSpecification.Samsung;

        private AddressableAssetSettings _settings;
        private AddressableAssetGroup _group;
        private ViewEntry _entry;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(Root);
            AssetDatabase.CreateFolder("Assets", "__ViewFilterTests");
            AssetDatabase.CreateFolder(Root, "Config");
            _settings = AddressableAssetSettings.Create(Root + "/Config", "TestAddressableAssetSettings", false, true);
            _group = _settings.CreateGroup("Views", false, false, false, null, typeof(BundledAssetGroupSchema));

            _entry = new ViewEntry(typeof(TestMainView), ViewLayer.Default,
                Variant("Desktop", Desktop),
                Variant("Mobile", Mobile),
                Variant("SamsungOnly", PlatformSpecification.Samsung),
                Variant("PortraitAll", PlatformSpecification.ALL, LayoutCondition.Portrait),
                Variant("Store", PlatformSpecification.UWP | PlatformSpecification.WebDesktop));
        }

        [TearDown]
        public void TearDown()
        {
            ViewVariantPlatformFilter.Restore(_settings);
            AssetDatabase.DeleteAsset(Root);
            AssetDatabase.Refresh();
        }

        private ViewVariant Variant(string name, PlatformSpecification platforms, LayoutCondition layout = default,
            string folder = null)
        {
            var path = $"{folder ?? Root}/{name}.prefab";
            var go = new GameObject(name);
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            var guid = AssetDatabase.AssetPathToGUID(path);
            if (folder == null)
                _settings.CreateOrMoveEntry(guid, _group, false, false).address = name;
            return new ViewVariant(new AssetReferenceGameObject(guid), platforms, layout);
        }

        private List<string> Stripped(PlatformSpecification platform, params ViewEntry[] entries)
        {
            var plan = ViewVariantPlatformFilter.CreatePlan(_settings, entries.Length == 0 ? new[] { _entry } : entries, platform);
            return plan.StripGuids.Select(guid => System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(guid)))
                .OrderBy(name => name).ToList();
        }

        [TestCase(PlatformSpecification.Windows, "Mobile,SamsungOnly,Store")]
        [TestCase(PlatformSpecification.Mac, "Mobile,SamsungOnly,Store")]
        [TestCase(PlatformSpecification.IOS, "Desktop,SamsungOnly,Store")]
        [TestCase(PlatformSpecification.GP, "Desktop,SamsungOnly,Store")]
        [TestCase(PlatformSpecification.Samsung, "Desktop,Store")]
        [TestCase(PlatformSpecification.UWP, "Desktop,Mobile,SamsungOnly")]
        [TestCase(PlatformSpecification.WebDesktop, "Desktop,Mobile,SamsungOnly")]
        public void LeavesOutVariantsForOtherPlatforms(PlatformSpecification platform, string expectedStripped) =>
            Assert.That(string.Join(",", Stripped(platform)), Is.EqualTo(expectedStripped));

        [Test]
        public void LayoutOnlyVariantsStayOnEveryPlatform()
        {
            foreach (var platform in new[]
                     {
                         PlatformSpecification.Windows, PlatformSpecification.Mac, PlatformSpecification.IOS, PlatformSpecification.GP,
                         PlatformSpecification.Samsung, PlatformSpecification.UWP, PlatformSpecification.WebDesktop
                     })
                Assert.That(Stripped(platform), Does.Not.Contain("PortraitAll"), platform.ToString());
        }

        [Test]
        public void YouTubeBuildKeepsBothYouTubeFormFactorsAndDropsPlainWeb()
        {
            // BuildPlatformMapping maps WebGL + YOUTUBE_BUILD to YouTube (both form factors: decided at runtime)
            var youTube = new ViewEntry(typeof(TestOtherView), ViewLayer.Default,
                Variant("YouTubeMobileOnly", PlatformSpecification.YouTubeMobile),
                Variant("YouTubeDesktopOnly", PlatformSpecification.YouTubeDesktop),
                Variant("WebOnly", PlatformSpecification.WebDesktop | PlatformSpecification.WebMobile),
                Variant("Fallback", PlatformSpecification.ALL));

            Assert.That(string.Join(",", Stripped(PlatformSpecification.YouTube, youTube)), Is.EqualTo("WebOnly"));
            Assert.That(string.Join(",", Stripped(PlatformSpecification.WebDesktop, youTube)),
                Is.EqualTo("YouTubeDesktopOnly,YouTubeMobileOnly"));
            Assert.That(string.Join(",", Stripped(PlatformSpecification.GP, youTube)),
                Is.EqualTo("WebOnly,YouTubeDesktopOnly,YouTubeMobileOnly"));
        }

        [Test]
        public void NothingIsRemovedForAnUnknownPlatform() =>
            Assert.That(Stripped(PlatformSpecification.None), Is.Empty);

        [Test]
        public void PrefabUsedByAKeptVariantStays()
        {
            // Another view keeps the "Mobile" prefab for Windows too
            var shared = _entry.Variants[1];
            var other = new ViewEntry(typeof(TestMainView), ViewLayer.Popup,
                new ViewVariant(shared.Prefab, PlatformSpecification.Windows));

            Assert.That(Stripped(PlatformSpecification.Windows, _entry, other), Does.Not.Contain("Mobile"));
            Assert.That(Stripped(PlatformSpecification.Windows, _entry, other), Does.Contain("SamsungOnly"));
        }

        [Test]
        public void PrefabAddressableThroughAFolderStaysWithAWarning()
        {
            AssetDatabase.CreateFolder(Root, "Folder");
            var inFolder = Variant("InFolder", PlatformSpecification.IOS, folder: Root + "/Folder");
            _settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(Root + "/Folder"), _group, false, false);
            var entry = new ViewEntry(typeof(TestMainView), ViewLayer.Default, inFolder);

            var plan = ViewVariantPlatformFilter.CreatePlan(_settings, new[] { entry }, PlatformSpecification.Windows);

            Assert.That(plan.StripGuids, Is.Empty);
            Assert.That(plan.Warnings.Single(), Does.Contain("InFolder.prefab"));
        }

        [Test]
        public void ApplyRemovesEntriesAndRestorePutsThemBack()
        {
            var mobile = _entry.Variants[1].Prefab.AssetGUID;
            _settings.AddLabel("remote", false);
            _settings.FindAssetEntry(mobile).SetLabel("remote", true, false, false);
            var plan = ViewVariantPlatformFilter.CreatePlan(_settings, new[] { _entry }, PlatformSpecification.Windows);

            var removed = ViewVariantPlatformFilter.Apply(_settings, plan);

            Assert.That(removed.Count, Is.EqualTo(3));
            Assert.That(_settings.FindAssetEntry(mobile), Is.Null);
            Assert.That(_settings.FindAssetEntry(_entry.Variants[0].Prefab.AssetGUID), Is.Not.Null);

            ViewVariantPlatformFilter.Restore(_settings);

            var restored = _settings.FindAssetEntry(mobile);
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.parentGroup, Is.EqualTo(_group));
            Assert.That(restored.address, Is.EqualTo("Mobile"));
            Assert.That(restored.labels, Is.EquivalentTo(new[] { "remote" }));
            Assert.That(_group.entries.Count, Is.EqualTo(5));
        }

        [Test]
        public void RestoreWithNothingPendingDoesNothing()
        {
            ViewVariantPlatformFilter.Restore(_settings);
            Assert.That(_group.entries.Count, Is.EqualTo(5));
        }
    }
}
