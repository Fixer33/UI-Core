using System;
using System.Collections.Generic;
using Core.Utilities;
using UnityEngine;

namespace UI
{
    /// <summary>When a view is loaded and instantiated.</summary>
    public enum ViewLoadPolicy
    {
        /// <summary>On first <c>Show</c> (or <c>Warm</c>).</summary>
        Lazy = 0,
        /// <summary>While its state (or, for global views, the game) starts: instantiated hidden before the state
        /// becomes active. For views shown right after entering, ones that must open without delay, and ones that
        /// register or show themselves. When a layout change destroys a hidden instance, a new one of the current
        /// variant is created right away.</summary>
        Preload = 1,
    }

    /// <summary>What happens to a view instance when it is hidden.</summary>
    public enum ViewKeepPolicy
    {
        /// <summary>Kept (hidden) until its state exits. Global views live all session.</summary>
        KeepWhileState = 0,
        /// <summary>Destroyed and its prefab released when hidden. For big, rarely opened views (shop, settings).
        /// Instances of an "any id" multi-instance entry go back to a pool instead.</summary>
        DestroyOnHide = 1,
    }

    /// <summary>
    /// One view a state (or the global scope) can show: its type, layer, policies and prefab variants. Replaces the
    /// old <c>UIInstaller</c> prefab list plus <c>UIViewCollectionOverrideBase</c> assets.
    /// </summary>
    /// <remarks>
    /// Views implementing <see cref="IMultipleViewInstance"/> are addressed by type and instance id. An entry serves
    /// one id (<see cref="InstanceId"/>), or every id that has no entry of its own (<see cref="AnyInstanceId"/>);
    /// instances of such an entry are pooled.
    /// </remarks>
    [Serializable]
    public class ViewEntry
    {
        [SerializeField] private TypeReference<IView> _type = new();
        [Tooltip("Multi-instance views (IMultipleViewInstance) only: the instance id this entry is for")]
        [SerializeField] private int _instanceId;
        [Tooltip("Multi-instance views only: serve every instance id that has no entry of its own. Hidden instances " +
                 "that are destroyed on hide go back to a pool")]
        [SerializeField] private bool _anyInstanceId;
        [Tooltip("Multi-instance \"any id\" entries only: hidden instances kept for reuse")]
        [SerializeField, Min(0)] private int _poolCapacity = 4;
        [SerializeField] private ViewLayer _layer;
        [SerializeField] private ViewLoadPolicy _load = ViewLoadPolicy.Lazy;
        [SerializeField] private ViewKeepPolicy _keep = ViewKeepPolicy.KeepWhileState;
        [Tooltip("First match wins; the last one is the default")]
        [SerializeField] private List<ViewVariant> _variants = new();

        public ViewEntry()
        {
        }

        public ViewEntry(Type viewType, ViewLayer layer, params ViewVariant[] variants)
        {
            _type = new TypeReference<IView>(viewType);
            _layer = layer;
            _variants = new List<ViewVariant>(variants ?? Array.Empty<ViewVariant>());
        }

        /// <summary>The view type, or null when unset or not found.</summary>
        public Type ViewType => _type != null && _type.IsSet ? _type.Get() : null;
        public int InstanceId => _instanceId;
        public bool AnyInstanceId => _anyInstanceId;
        public int PoolCapacity => _poolCapacity;
        public ViewLayer Layer => _layer;
        public ViewLoadPolicy Load => _load;
        public ViewKeepPolicy Keep => _keep;
        public IReadOnlyList<ViewVariant> Variants => _variants;

        /// <summary>True when the type implements <see cref="IMultipleViewInstance"/>.</summary>
        public bool IsMultiInstance => ViewType != null && typeof(IMultipleViewInstance).IsAssignableFrom(ViewType);

        #region Building in code

        public ViewEntry WithLoad(ViewLoadPolicy load)
        {
            _load = load;
            return this;
        }

        public ViewEntry WithKeep(ViewKeepPolicy keep)
        {
            _keep = keep;
            return this;
        }

        /// <summary>For multi-instance views: the instance id this entry is for.</summary>
        public ViewEntry WithInstanceId(int id)
        {
            _instanceId = id;
            _anyInstanceId = false;
            return this;
        }

        /// <summary>For multi-instance views: serve every id without an entry of its own, pooling up to
        /// <paramref name="poolCapacity"/> hidden instances.</summary>
        public ViewEntry WithAnyInstanceId(int poolCapacity = 4)
        {
            _anyInstanceId = true;
            _poolCapacity = Mathf.Max(0, poolCapacity);
            return this;
        }

        #endregion

        public override string ToString()
        {
            var name = ViewType?.Name ?? _type?.ToString() ?? "(no type)";
            if (IsMultiInstance)
                name += _anyInstanceId ? "[any id]" : $"[{_instanceId}]";
            return name;
        }

#if UNITY_EDITOR
        /// <summary>Problems with this entry, for inspectors and build checks.</summary>
        public void Editor_CollectProblems(List<string> problems)
        {
            if (_type == null || _type.IsSet == false)
            {
                problems.Add("A view entry has no type.");
                return;
            }

            if (ViewType == null)
            {
                problems.Add($"View type '{_type}' was not found.");
                return;
            }

            if (_variants.Count == 0)
                problems.Add($"{this}: no variants.");

            for (int i = 0; i < _variants.Count; i++)
            {
                if (_variants[i] == null || _variants[i].HasPrefab == false)
                    problems.Add($"{this}: variant {i} has no prefab.");
            }
        }
#endif
    }
}
