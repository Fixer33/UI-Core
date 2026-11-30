using System;
using System.Collections.Generic;
using UnityEngine;

namespace UI
{
    /// <summary>One layer in <see cref="UILayerSettings"/>.</summary>
    [Serializable]
    public sealed class UILayerDefinition
    {
        [SerializeField] private string _id;
        [SerializeField] private string _name;
        [Tooltip("Showing a view on this layer hides the views on every layer above it")]
        [SerializeField] private bool _hidesLayersAbove;

        public UILayerDefinition(string id, string name, bool hidesLayersAbove = false)
        {
            _id = id;
            _name = name;
            _hidesLayersAbove = hidesLayersAbove;
        }

        public string Id => _id;
        public string Name => _name;
        public bool HidesLayersAbove => _hidesLayersAbove;
        public ViewLayer Layer => new(_id, _name);

        /// <summary>Default and Popup always exist and can't be removed (they can be moved).</summary>
        public bool IsBuiltIn => _id == ViewLayer.DefaultId || _id == ViewLayer.PopupId;

        internal void Repair(string id, string name)
        {
            _id = id;
            if (string.IsNullOrWhiteSpace(_name))
                _name = name;
        }
    }

    /// <summary>
    /// The project's ordered list of UI layers, edited in Project Settings → Fixer33 → UI Layers and stored in an
    /// asset (by default <see cref="DefaultAssetPath"/>) so the runtime can read it. Referenced by the
    /// <see cref="GlobalViewsModule"/> on the game states config.
    /// </summary>
    /// <remarks>
    /// <para>A layer's sorting order range comes from its position: <c>position × BandSize</c> up to the next band.
    /// Reordering the list is all it takes. Default and Popup always exist; every layer, those two included, can be
    /// moved to any position.</para>
    /// <para>These are UI layers only: they set <c>Canvas.sortingOrder</c> on view canvases and don't touch Unity's
    /// GameObject layers or Sorting Layers.</para>
    /// </remarks>
    [CreateAssetMenu(fileName = "UI Layers", menuName = "UI/UI Layers", order = 0)]
    public sealed class UILayerSettings : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/Settings/Fixer33/UI Layers.asset";
        public const int DefaultBandSize = 100;

        [Tooltip("Sorting orders each layer gets: the layer at position N uses N × band size up to the next band")]
        [SerializeField, Min(1)] private int _bandSize = DefaultBandSize;
        [SerializeField] private List<UILayerDefinition> _layers = CreateDefaultLayers();

        /// <summary>Raised when the list changes in the editor (reorder, rename, new layer).</summary>
        public event Action Changed;

        public int BandSize => Mathf.Max(1, _bandSize);
        public IReadOnlyList<UILayerDefinition> Layers => _layers;

        /// <summary>Settings with only Default (hides the layers above it) and Popup, for code and tests.</summary>
        public static UILayerSettings CreateDefault() => Create(DefaultBandSize, CreateDefaultLayers().ToArray());

        /// <summary>Settings built in code (tests, tools). Default and Popup are added at the end when missing.</summary>
        public static UILayerSettings Create(int bandSize, params UILayerDefinition[] layers)
        {
            var settings = CreateInstance<UILayerSettings>();
            settings.name = "UI Layers (code)";
            settings.hideFlags = HideFlags.DontSave;
            settings._bandSize = bandSize;
            settings._layers = new List<UILayerDefinition>(layers ?? Array.Empty<UILayerDefinition>());
            settings.EnsureBuiltInLayers();
            return settings;
        }

        /// <summary>Default and Popup plus the legacy layers (Custom1..4), for legacy mode without a layers asset.</summary>
        public static UILayerSettings CreateLegacy()
        {
            var settings = CreateDefault();
            settings.AddLegacyLayers();
            return settings;
        }

        /// <summary>The ids of the layers legacy code uses (<c>UILayer.Custom1..4</c>), in the order of the old enum:
        /// Main, Custom1, Custom2, Popups, Custom3, Custom4.</summary>
        public static readonly string[] LegacyBeforePopupIds = { "Custom1", "Custom2" };
        public static readonly string[] LegacyAfterPopupIds = { "Custom3", "Custom4" };

        /// <summary>True when Custom1..4 (what legacy <c>UIManager</c> code uses) are in the list.</summary>
        public bool HasLegacyLayers
        {
            get
            {
                foreach (var id in LegacyBeforePopupIds)
                {
                    if (IndexOf(new ViewLayer(id, id)) < 0)
                        return false;
                }

                foreach (var id in LegacyAfterPopupIds)
                {
                    if (IndexOf(new ViewLayer(id, id)) < 0)
                        return false;
                }

                return true;
            }
        }

        /// <summary>A runtime copy (not saved) with the legacy layers added: Custom1 and Custom2 just before Popup,
        /// Custom3 and Custom4 just after it, so the order is the old enum's. Existing layers keep their positions and
        /// settings. The copy follows the new list, not later edits of this asset.</summary>
        public UILayerSettings CreateWithLegacyLayers()
        {
            var layers = new List<UILayerDefinition>();
            foreach (var layer in _layers)
                layers.Add(new UILayerDefinition(layer.Id, layer.Name, layer.HidesLayersAbove));

            var copy = Create(_bandSize, layers.ToArray());
            copy.name = name + " (with legacy layers)";
            copy.AddLegacyLayers();
            return copy;
        }

        private void AddLegacyLayers()
        {
            var popup = IndexOf(ViewLayer.Popup);
            foreach (var id in LegacyBeforePopupIds)
            {
                if (IndexOf(new ViewLayer(id, id)) >= 0)
                    continue;

                _layers.Insert(popup, new UILayerDefinition(id, id));
                popup++;
            }

            var after = IndexOf(ViewLayer.Popup) + 1;
            foreach (var id in LegacyAfterPopupIds)
            {
                if (IndexOf(new ViewLayer(id, id)) >= 0)
                    continue;

                _layers.Insert(after, new UILayerDefinition(id, id));
                after++;
            }
        }

        /// <summary>Position of <paramref name="layer"/> in the list, or -1.</summary>
        public int IndexOf(ViewLayer layer)
        {
            var id = layer.Id;
            for (int i = 0; i < _layers.Count; i++)
            {
                if (_layers[i] != null && _layers[i].Id == id)
                    return i;
            }

            return -1;
        }

        public bool TryGet(ViewLayer layer, out UILayerDefinition definition)
        {
            var index = IndexOf(layer);
            definition = index >= 0 ? _layers[index] : null;
            return definition != null;
        }

        /// <summary>The lowest sorting order of <paramref name="layer"/>: position × <see cref="BandSize"/>. A layer
        /// that is not in the list gets Default's.</summary>
        public int GetBaseSortingOrder(ViewLayer layer)
        {
            var index = IndexOf(layer);
            if (index < 0)
                index = IndexOf(ViewLayer.Default);
            return Mathf.Max(0, index) * BandSize;
        }

        /// <summary>The sorting order of a view canvas on <paramref name="layer"/>: the layer's base order plus
        /// <paramref name="orderInLayer"/>, kept inside the layer's band.</summary>
        public int GetSortingOrder(ViewLayer layer, int orderInLayer) =>
            GetBaseSortingOrder(layer) + Mathf.Clamp(orderInLayer, 0, BandSize - 1);

        /// <summary>The current name of <paramref name="layer"/>, or the name stored in the reference.</summary>
        public string GetName(ViewLayer layer) => TryGet(layer, out var definition) ? definition.Name : layer.Name;

        /// <summary>Makes sure Default and Popup exist, ids are set and unique. Returns true when it changed anything.</summary>
        public bool EnsureBuiltInLayers()
        {
            var changed = false;
            _layers ??= new List<UILayerDefinition>();
            if (_layers.RemoveAll(l => l == null) > 0)
                changed = true;

            var ids = new HashSet<string>();
            foreach (var layer in _layers)
            {
                if (string.IsNullOrEmpty(layer.Id) || ids.Contains(layer.Id))
                {
                    layer.Repair(Guid.NewGuid().ToString("N"), "Layer");
                    changed = true;
                }

                ids.Add(layer.Id);
            }

            if (ids.Contains(ViewLayer.DefaultId) == false)
            {
                _layers.Insert(0, new UILayerDefinition(ViewLayer.DefaultId, "Default", true));
                changed = true;
            }

            if (ids.Contains(ViewLayer.PopupId) == false)
            {
                _layers.Add(new UILayerDefinition(ViewLayer.PopupId, "Popup"));
                changed = true;
            }

            return changed;
        }

        /// <summary>Moves a layer (any layer, Default and Popup included) to <paramref name="index"/> and raises
        /// <see cref="Changed"/>. Returns false when the layer is not in the list.</summary>
        public bool Move(ViewLayer layer, int index)
        {
            var from = IndexOf(layer);
            if (from < 0)
                return false;

            var definition = _layers[from];
            _layers.RemoveAt(from);
            _layers.Insert(Mathf.Clamp(index, 0, _layers.Count), definition);
            NotifyChanged();
            return true;
        }

        /// <summary>Call after editing the list from code or an editor.</summary>
        public void NotifyChanged() => Changed?.Invoke();

        private static List<UILayerDefinition> CreateDefaultLayers() => new()
        {
            new UILayerDefinition(ViewLayer.DefaultId, "Default", true),
            new UILayerDefinition(ViewLayer.PopupId, "Popup"),
        };

#if UNITY_EDITOR
        private void OnValidate()
        {
            EnsureBuiltInLayers();
            if (_bandSize < 1)
                _bandSize = 1;
            if ((long)_bandSize * _layers.Count > short.MaxValue)
                Debug.LogWarning($"[UI Layers] {_layers.Count} layers × band size {_bandSize} exceeds the highest " +
                                 $"canvas sorting order ({short.MaxValue}). Use a smaller band size.", this);
            Changed?.Invoke();
        }
#endif
    }
}
