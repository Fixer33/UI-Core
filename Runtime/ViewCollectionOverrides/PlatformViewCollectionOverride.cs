using Core.Utilities;
using UnityEngine;

#pragma warning disable CS0618 // The legacy API refers to itself

namespace UI.ViewCollectionOverrides
{
    [System.Obsolete("Replaced by view variants: use a ViewVariant with Platforms instead. See Documentation/Migration 1.x to 2.0.md in com.fixer33.ui-core.")]
    [CreateAssetMenu(fileName = "Platform override", menuName = "UI/View collection overrides/Platform", order = 0)]
    public class PlatformViewCollectionOverride : UIViewCollectionOverrideBase
    {
        [SerializeField] private PlatformSpecification _platform;
        
        public override bool CanBeUsed() => PlatformUtility.IsForCurrentPlatform(_platform);
    }
}