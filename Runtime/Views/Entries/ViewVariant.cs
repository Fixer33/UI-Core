using System;
using Core.Layout;
using Core.Utilities;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace UI
{
    public enum LayoutOrientationFilter
    {
        Any = 0,
        /// <summary>Taller than wide. A square screen counts as both portrait and landscape.</summary>
        Portrait = 1,
        /// <summary>Wider than tall. A square screen counts as both portrait and landscape.</summary>
        Landscape = 2,
    }

    /// <summary>
    /// Which screen layouts a <see cref="ViewVariant"/> is for: an orientation and, optionally, a range of
    /// <see cref="ScreenLayout.ShortSideRatio"/> (short side / long side, the same in both orientations: phones are
    /// about 0.45-0.56, tablets about 0.65-0.8, square screens 1). <c>default</c> matches every layout.
    /// </summary>
    [Serializable]
    public struct LayoutCondition
    {
        [SerializeField] private LayoutOrientationFilter _orientation;
        [Tooltip("Also require the short side / long side ratio to be in a range (e.g. 0.65-1 for tablets)")]
        [SerializeField] private bool _limitShortSideRatio;
        [SerializeField, Range(0f, 1f)] private float _minShortSideRatio;
        [Tooltip("0 means no upper limit")]
        [SerializeField, Range(0f, 1f)] private float _maxShortSideRatio;

        public LayoutCondition(LayoutOrientationFilter orientation, float? minShortSideRatio = null,
            float? maxShortSideRatio = null)
        {
            _orientation = orientation;
            _limitShortSideRatio = minShortSideRatio.HasValue || maxShortSideRatio.HasValue;
            _minShortSideRatio = minShortSideRatio ?? 0f;
            _maxShortSideRatio = maxShortSideRatio ?? 1f;
        }

        public static LayoutCondition Any => default;
        public static LayoutCondition Portrait => new(LayoutOrientationFilter.Portrait);
        public static LayoutCondition Landscape => new(LayoutOrientationFilter.Landscape);

        /// <summary>Short side / long side in [min, max] (inclusive), any orientation unless given.</summary>
        public static LayoutCondition ShortSideRatio(float min, float max,
            LayoutOrientationFilter orientation = LayoutOrientationFilter.Any) => new(orientation, min, max);

        public LayoutOrientationFilter Orientation => _orientation;
        public bool LimitsShortSideRatio => _limitShortSideRatio;
        public float MinShortSideRatio => _minShortSideRatio;
        public float MaxShortSideRatio => _maxShortSideRatio;

        public bool Matches(ScreenLayout layout)
        {
            switch (_orientation)
            {
                case LayoutOrientationFilter.Portrait when layout.Orientation == LayoutOrientation.Landscape:
                case LayoutOrientationFilter.Landscape when layout.Orientation == LayoutOrientation.Portrait:
                    return false;
            }

            if (_limitShortSideRatio == false)
                return true;

            // A max of 0 (an untouched field) means no upper limit
            var max = _maxShortSideRatio <= 0f ? 1f : _maxShortSideRatio;
            var ratio = layout.ShortSideRatio;
            return ratio >= _minShortSideRatio && ratio <= max;
        }

        public override string ToString()
        {
            var text = _orientation.ToString();
            if (_limitShortSideRatio)
                text += $", ratio {_minShortSideRatio:0.##}-{_maxShortSideRatio:0.##}";
            return text;
        }
    }

    /// <summary>
    /// One prefab of a view, for some platforms and screen layouts. In <see cref="ViewEntry.Variants"/> the first
    /// variant that matches wins and the last one is the default.
    /// </summary>
    [Serializable]
    public class ViewVariant
    {
        [SerializeField] private PlatformSpecification _platforms = PlatformSpecification.ALL;
        [SerializeField] private LayoutCondition _layout;
        [SerializeField] private AssetReferenceGameObject _prefab;
        // Not serialized: only set in code, for the legacy scope (direct references, no Addressables)
        [NonSerialized] private GameObject _directPrefab;

        public ViewVariant()
        {
        }

        /// <summary>A variant that references the prefab directly instead of through Addressables. Only for code that
        /// builds entries at runtime (the legacy <c>UIInstaller</c> scope); it is not serialized, and only scopes that
        /// load through <see cref="DirectContentBackend"/> can load it.</summary>
        public static ViewVariant FromPrefab(GameObject prefab, PlatformSpecification platforms = PlatformSpecification.ALL,
            LayoutCondition layout = default) => new() { _directPrefab = prefab, _platforms = platforms, _layout = layout };

        public ViewVariant(AssetReferenceGameObject prefab, PlatformSpecification platforms = PlatformSpecification.ALL,
            LayoutCondition layout = default)
        {
            _prefab = prefab;
            _platforms = platforms;
            _layout = layout;
        }

        public PlatformSpecification Platforms => _platforms;
        public LayoutCondition Layout => _layout;
        public AssetReferenceGameObject Prefab => _prefab;
        /// <summary>The prefab of a variant made with <see cref="FromPrefab"/>, else null.</summary>
        public GameObject DirectPrefab => _directPrefab;
        /// <summary>What the content scope loads: the direct prefab, else the Addressables reference.</summary>
        public object ContentKey => _directPrefab != null ? _directPrefab : _prefab;

        /// <summary>True when a prefab is assigned.</summary>
        public bool HasPrefab => _directPrefab != null || _prefab != null && _prefab.RuntimeKeyIsValid();

        /// <summary>True for this platform and layout. With an unknown platform (<see cref="PlatformSpecification.None"/>)
        /// only variants for <see cref="PlatformSpecification.ALL"/> match.</summary>
        public bool Matches(PlatformSpecification platform, ScreenLayout layout) =>
            MatchesPlatform(platform) && _layout.Matches(layout);

        public bool MatchesPlatform(PlatformSpecification platform) =>
            platform == PlatformSpecification.None
                ? _platforms == PlatformSpecification.ALL
                : (_platforms & platform) != 0;

        public override string ToString() => $"{_platforms}, {_layout}";
    }
}
