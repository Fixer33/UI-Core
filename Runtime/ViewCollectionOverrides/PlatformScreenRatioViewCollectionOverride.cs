using Core.Utilities;
using UnityEngine;

#pragma warning disable CS0618 // The legacy API refers to itself

namespace UI.ViewCollectionOverrides
{
    [System.Obsolete("Replaced by view variants: use a ViewVariant with Platforms and a LayoutCondition (short side ratio) instead. See Documentation/Migration 1.x to 2.0.md in com.fixer33.ui-core.")]
    [CreateAssetMenu(fileName = "Platform screen ratio override", menuName = "UI/View collection overrides/Platform and screen ratio", order = 0)]
    public class PlatformScreenRatioViewCollectionOverride : UIViewCollectionOverrideBase
    {
        [SerializeField] private PlatformSpecification _platform;
        [SerializeField] private float _minScreenRatio, _maxScreenRatio;
        
        public override bool CanBeUsed()
        {
            if (PlatformUtility.IsForCurrentPlatform(_platform) == false)
                return false;
            
            float screenRatio = Screen.width * 1f / Screen.height;
            return screenRatio >= _minScreenRatio && screenRatio <= _maxScreenRatio;
        }
    }
}