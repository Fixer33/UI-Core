using UnityEngine;

#pragma warning disable CS0618 // The legacy API refers to itself

namespace UI.ViewCollectionOverrides
{
    [System.Obsolete("Replaced by view variants: use a ViewVariant with a LayoutCondition (orientation or short side ratio) instead. See Documentation/Migration 1.x to 2.0.md in com.fixer33.ui-core.")]
    [CreateAssetMenu(fileName = "Ratio override", menuName = "UI/View collection overrides/Screen ratio", order = 0)]
    public class ScreenRatioViewCollectionOverride : UIViewCollectionOverrideBase
    {
        [SerializeField] private float _minScreenRatio, _maxScreenRatio;
        
        public override bool CanBeUsed()
        {
            float screenRatio = Screen.width * 1f / Screen.height;
            return screenRatio >= _minScreenRatio && screenRatio <= _maxScreenRatio;
        }
    }
}