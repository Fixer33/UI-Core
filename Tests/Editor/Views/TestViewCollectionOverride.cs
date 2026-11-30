using System.Reflection;
using UnityEngine;

#pragma warning disable CS0618 // Tests the legacy API

namespace UI.Editor.Tests.Views
{
    /// <summary>A usable-on-demand override for the selection tests.</summary>
    public sealed class TestViewCollectionOverride : UIViewCollectionOverrideBase
    {
        public bool Usable;

        public override bool CanBeUsed() => Usable;

        public void SetPrefabs(params GameObject[] prefabs) =>
            typeof(UIViewCollectionOverrideBase).GetField("_viewPrefabOverrides", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(this, prefabs);
    }
}
