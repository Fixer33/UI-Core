using System;
using UnityEngine;

#pragma warning disable CS0618 // FromLegacy maps the obsolete UILayer

namespace UI
{
    /// <summary>
    /// A UI layer from the project's layer list (Project Settings → Fixer33 → UI Layers). Stored by a stable id, so
    /// renaming or reordering layers never breaks references. Pick one in the Inspector from a dropdown.
    /// </summary>
    /// <remarks>
    /// <para>UI layers only set <c>Canvas.sortingOrder</c> ranges on view canvases. They don't use or change Unity's
    /// GameObject layers or Sorting Layers.</para>
    /// <para>Called <c>ViewLayer</c> rather than <c>UILayer</c> because the legacy <see cref="UILayer"/> enum lives in
    /// the same <c>UI</c> namespace as <see cref="IView"/>; a struct of the same name would be ambiguous in every
    /// file that uses views. <c>default(ViewLayer)</c> is <see cref="Default"/>.</para>
    /// </remarks>
    [Serializable]
    public struct ViewLayer : IEquatable<ViewLayer>
    {
        public const string DefaultId = "default";
        public const string PopupId = "popup";

        [SerializeField] private string _id;
        [Tooltip("Name when the layer was picked; only for logs when the settings asset is not available")]
        [SerializeField] private string _name;

        public ViewLayer(string id, string name)
        {
            _id = id;
            _name = name;
        }

        /// <summary>The main screen layer. Always exists.</summary>
        public static ViewLayer Default => new(DefaultId, "Default");

        /// <summary>The popup layer. Always exists.</summary>
        public static ViewLayer Popup => new(PopupId, "Popup");

        /// <summary>Stable id. Empty ids mean <see cref="Default"/>.</summary>
        public string Id => string.IsNullOrEmpty(_id) ? DefaultId : _id;

        /// <summary>The name stored with the reference. <see cref="UILayerSettings"/> has the current one.</summary>
        public string Name => string.IsNullOrEmpty(_name) ? (string.IsNullOrEmpty(_id) ? "Default" : _id) : _name;

        public bool IsDefault => Id == DefaultId;
        public bool IsPopup => Id == PopupId;

        /// <summary>The layer that a legacy <see cref="UILayer"/> value maps to: <c>Main</c> → Default,
        /// <c>Popups</c> → Popup, <c>Custom1..4</c> → layers with ids and names "Custom1".."Custom4".</summary>
        public static ViewLayer FromLegacy(UILayer legacy)
        {
            switch (legacy)
            {
                case UILayer.Main:
                    return Default;
                case UILayer.Popups:
                    return Popup;
                default:
                    var name = legacy.ToString();
                    return new ViewLayer(name, name);
            }
        }

        public bool Equals(ViewLayer other) => Id == other.Id;
        public override bool Equals(object obj) => obj is ViewLayer other && Equals(other);
        public override int GetHashCode() => Id.GetHashCode();
        public static bool operator ==(ViewLayer a, ViewLayer b) => a.Equals(b);
        public static bool operator !=(ViewLayer a, ViewLayer b) => !a.Equals(b);
        public override string ToString() => Name;
    }
}
