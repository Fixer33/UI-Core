using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Core.Editor.Content;
using Core.States;
using Core.Utilities;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace UI.Editor
{
    /// <summary>
    /// Keeps view variants for other platforms out of the content build. A variant whose <see cref="ViewVariant.Platforms"/>
    /// doesn't include the build's platform is never selected at runtime, so its prefab (and everything only it needs)
    /// would only add size. Layout-only variants (portrait, landscape, aspect ratio) always stay.
    /// </summary>
    /// <remarks>
    /// Mechanism: for the build, the Addressables entries of those prefabs are taken out of their groups, and put back
    /// when the build ends. A prefab that a kept variant of any view also uses stays. The removed entries are written to
    /// <c>Library/Fixer33/ViewVariantFilter.json</c> first, so a failed build, a crash or a domain reload can't lose
    /// them: they are restored after the build, on the next editor tick after a failed one, and on editor load.
    /// </remarks>
    public sealed class ViewVariantPlatformFilter : BuildPlayerProcessor, IPostprocessBuildWithReport
    {
        private static string BackupPath => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".",
            "Library", "Fixer33", "ViewVariantFilter.json");

        /// <summary>A <see cref="BuildPlayerProcessor"/> step: Addressables builds the content in its own
        /// <c>PrepareForBuild</c> (order 1), before any <c>IPreprocessBuildWithReport</c> callback, so the entries have to
        /// be out by then. After the Addressables setup (-30).</summary>
        public override int callbackOrder => -20;

        /// <summary>One entry taken out of a group.</summary>
        [Serializable]
        public sealed class RemovedEntry
        {
            public string Guid;
            public string Group;
            public string Address;
            public List<string> Labels = new();
            public string AssetPath;
        }

        public sealed class Plan
        {
            public PlatformSpecification Platform;
            /// <summary>Prefab GUIDs only used by variants for other platforms.</summary>
            public readonly List<string> StripGuids = new();
            /// <summary>Prefabs that could not be removed, with the reason.</summary>
            public readonly List<string> Warnings = new();
            public int VariantsTotal;
            public int VariantsForOtherPlatforms;
        }

        [Serializable]
        private sealed class Backup
        {
            public List<RemovedEntry> Entries = new();
        }

        [InitializeOnLoadMethod]
        private static void RestoreAfterReload() => EditorApplication.delayCall += () =>
        {
            if (File.Exists(BackupPath) && BuildPipeline.isBuildingPlayer == false)
                Restore(AddressableAssetSettingsDefaultObject.GetSettings(false));
        };

        public override void PrepareForBuild(BuildPlayerContext buildPlayerContext)
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            if (settings == null)
                return;

            // Left over from an earlier failed run
            Restore(settings);

            var platform = BuildPlatformMapping.ForTarget(buildPlayerContext.BuildPlayerOptions.target);
            var plan = CreatePlan(settings, CollectEntries(), platform);
            foreach (var warning in plan.Warnings)
                Debug.LogWarning($"[ViewVariantPlatformFilter] {warning}");

            var removed = Apply(settings, plan);
            Debug.Log($"[ViewVariantPlatformFilter] Platform {platform}: {plan.VariantsForOtherPlatforms} of " +
                      $"{plan.VariantsTotal} view variant(s) are for other platforms, {removed.Count} prefab(s) left out of the content build.");

            // A failed build never reaches the postprocess step: restore on the first editor tick after it
            if (removed.Count > 0)
                EditorApplication.delayCall += RestoreWhenBuildEnds;
        }

        public void OnPostprocessBuild(BuildReport report) =>
            Restore(AddressableAssetSettingsDefaultObject.GetSettings(false));

        private static void RestoreWhenBuildEnds()
        {
            if (File.Exists(BackupPath) == false)
                return;

            if (BuildPipeline.isBuildingPlayer)
                EditorApplication.delayCall += RestoreWhenBuildEnds;
            else
                Restore(AddressableAssetSettingsDefaultObject.GetSettings(false));
        }

        [MenuItem("Tools/Fixer33/Content/Check view variants for active platform")]
        private static void PreviewFromMenu()
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            var platform = BuildPlatformMapping.ForActiveBuildTarget();
            var plan = CreatePlan(settings, CollectEntries(), platform);
            Debug.Log(Describe(plan, settings));
        }

        [MenuItem("Tools/Fixer33/Content/Build Addressables for active platform (filtered)")]
        private static void BuildFromMenu()
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(false);
            if (settings == null)
            {
                Debug.Log("[ViewVariantPlatformFilter] The project has no Addressables settings.");
                return;
            }

            AddressablesBuildSetup.Ensure(settings);
            var plan = CreatePlan(settings, CollectEntries(), BuildPlatformMapping.ForActiveBuildTarget());
            try
            {
                Apply(settings, plan);
                Debug.Log(Describe(plan, settings));
                AddressableAssetSettings.BuildPlayerContent();
            }
            finally
            {
                Restore(settings);
            }
        }

        /// <summary>Every view entry on game state definitions and the game states config assets of the project.</summary>
        public static List<ViewEntry> CollectEntries()
        {
            var entries = new List<ViewEntry>();
            foreach (var guid in AssetDatabase.FindAssets("t:GameStateDefinition"))
            {
                var definition = AssetDatabase.LoadAssetAtPath<GameStateDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (definition == null)
                    continue;

                foreach (var module in definition.Modules.OfType<StateViewsModule>())
                    entries.AddRange(module.Views.Where(entry => entry != null));
            }

            foreach (var guid in AssetDatabase.FindAssets("t:GameStatesConfig"))
            {
                var config = AssetDatabase.LoadAssetAtPath<GameStatesConfig>(AssetDatabase.GUIDToAssetPath(guid));
                if (config == null)
                    continue;

                foreach (var module in config.Modules.OfType<GlobalViewsModule>())
                    entries.AddRange(module.Views.Where(entry => entry != null));
            }

            return entries;
        }

        /// <summary>
        /// Which prefabs the build leaves out for <paramref name="platform"/>. With <see cref="PlatformSpecification.None"/>
        /// (a target without a platform) nothing is removed. A prefab is removed only when no kept variant of any entry
        /// uses it, and only when it has an entry of its own in a group (not through a folder entry).
        /// </summary>
        public static Plan CreatePlan(AddressableAssetSettings settings, IEnumerable<ViewEntry> entries, PlatformSpecification platform)
        {
            var plan = new Plan { Platform = platform };
            var kept = new HashSet<string>();
            var other = new HashSet<string>();

            foreach (var entry in entries)
            {
                foreach (var variant in entry.Variants)
                {
                    if (variant == null || variant.HasPrefab == false)
                        continue;

                    plan.VariantsTotal++;
                    var guid = variant.Prefab.AssetGUID;
                    if (platform == PlatformSpecification.None || variant.MatchesPlatform(platform))
                    {
                        kept.Add(guid);
                        continue;
                    }

                    plan.VariantsForOtherPlatforms++;
                    other.Add(guid);
                }
            }

            foreach (var guid in other.Where(guid => kept.Contains(guid) == false).OrderBy(guid => guid))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (settings == null || settings.FindAssetEntry(guid) != null)
                {
                    plan.StripGuids.Add(guid);
                }
                else if (settings.FindAssetEntry(guid, true) != null)
                {
                    plan.Warnings.Add($"{path} is for other platforms but Addressable through a folder entry, so it stays in the build.");
                }
            }

            return plan;
        }

        /// <summary>Takes the planned prefabs out of their groups, after saving them for <see cref="Restore"/>.</summary>
        public static List<RemovedEntry> Apply(AddressableAssetSettings settings, Plan plan)
        {
            var removed = new List<RemovedEntry>();
            if (settings == null)
                return removed;

            foreach (var guid in plan.StripGuids)
            {
                var entry = settings.FindAssetEntry(guid);
                if (entry?.parentGroup == null)
                    continue;

                removed.Add(new RemovedEntry
                {
                    Guid = guid,
                    Group = entry.parentGroup.Name,
                    Address = entry.address,
                    Labels = entry.labels.ToList(),
                    AssetPath = entry.AssetPath
                });
            }

            if (removed.Count == 0)
                return removed;

            Directory.CreateDirectory(Path.GetDirectoryName(BackupPath));
            File.WriteAllText(BackupPath, JsonUtility.ToJson(new Backup { Entries = removed }));

            foreach (var item in removed)
                settings.RemoveAssetEntry(item.Guid, false);
            return removed;
        }

        /// <summary>Puts back every entry saved by <see cref="Apply"/>. Safe to call when nothing is pending.</summary>
        public static void Restore(AddressableAssetSettings settings)
        {
            if (File.Exists(BackupPath) == false)
                return;

            Backup backup;
            try
            {
                backup = JsonUtility.FromJson<Backup>(File.ReadAllText(BackupPath));
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ViewVariantPlatformFilter] The backup of removed entries is unreadable: {exception.Message}");
                return;
            }

            if (settings == null)
            {
                Debug.LogError("[ViewVariantPlatformFilter] Addressables settings are missing; the removed view prefab entries can't be restored. " +
                               $"They are listed in {BackupPath}.");
                return;
            }

            // Reverse order puts each entry back in the slot it left, so the group asset keeps its entry order
            for (var i = backup.Entries.Count - 1; i >= 0; i--)
            {
                var item = backup.Entries[i];
                var group = settings.FindGroup(item.Group);
                if (group == null)
                {
                    Debug.LogError($"[ViewVariantPlatformFilter] Group '{item.Group}' is gone; {item.AssetPath} was not restored.");
                    continue;
                }

                if (settings.FindAssetEntry(item.Guid) != null)
                    continue;

                var entry = settings.CreateOrMoveEntry(item.Guid, group, false, false);
                if (entry == null)
                    continue;

                entry.SetAddress(item.Address, false);
                foreach (var label in item.Labels)
                {
                    settings.AddLabel(label, false);
                    entry.SetLabel(label, true, false, false);
                }
            }

            File.Delete(BackupPath);
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
            AssetDatabase.SaveAssets();
        }

        public static string Describe(Plan plan, AddressableAssetSettings settings)
        {
            var text = new System.Text.StringBuilder(
                $"[ViewVariantPlatformFilter] Platform {plan.Platform}: {plan.VariantsForOtherPlatforms} of {plan.VariantsTotal} " +
                $"view variant(s) are for other platforms, {plan.StripGuids.Count} prefab(s) would be left out of the content build");
            if (plan.Platform == PlatformSpecification.None)
                text.Append(" (this build target has no platform, so nothing is filtered)");
            text.Append(settings == null ? ". The project has no Addressables settings." : ".");
            foreach (var guid in plan.StripGuids)
                text.Append($"\n  - {AssetDatabase.GUIDToAssetPath(guid)}");
            foreach (var warning in plan.Warnings)
                text.Append($"\n  ! {warning}");
            return text.ToString();
        }
    }
}
