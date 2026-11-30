using System;
using System.Collections.Generic;
using System.Threading;
using Core.Content;
using Core.Layout;
using Core.States;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Zenject;

namespace UI
{
    /// <summary>
    /// The views of one scope: the global scope or one entered game state. Holds the scope's view entries and the
    /// instances created from them. Made and released by <see cref="ViewService"/>; bound in the scope's container.
    /// </summary>
    public sealed class ViewRegistry
    {
        private readonly List<ViewEntry> _entries;
        private readonly Dictionary<(Type type, int id), ViewEntry> _exact = new();
        private readonly Dictionary<Type, ViewEntry> _anyId = new();
        private readonly Dictionary<(Type type, int id), ViewSlot> _slots = new();
        private readonly Dictionary<ViewEntry, Stack<PooledView>> _pools = new();
        private readonly CancellationTokenSource _lifetime;

        internal ViewRegistry(string owner, DiContainer container, ContentScope content, GameStateContext state,
            IReadOnlyList<ViewEntry> entries, CancellationToken parentLifetime)
        {
            Owner = owner;
            Container = container;
            Content = content;
            State = state;
            _lifetime = parentLifetime.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(parentLifetime)
                : new CancellationTokenSource();

            _entries = new List<ViewEntry>();
            if (entries == null)
                return;

            foreach (var entry in entries)
            {
                var type = entry?.ViewType;
                if (type == null)
                {
                    if (entry != null)
                        Debug.LogError(ViewService.LOG_PREFIX + $"{owner}: view entry '{entry}' has no type, or it was not found.");
                    continue;
                }

                if (typeof(IView).IsAssignableFrom(type) == false || type.IsAbstract)
                {
                    Debug.LogError(ViewService.LOG_PREFIX + $"{owner}: '{type.Name}' is not a concrete view type.");
                    continue;
                }

                _entries.Add(entry);
                if (entry.IsMultiInstance && entry.AnyInstanceId)
                {
                    if (_anyId.TryAdd(type, entry) == false)
                        Debug.LogError(ViewService.LOG_PREFIX + $"{owner}: more than one \"any id\" entry for {type.Name}.");
                    continue;
                }

                var key = (type, entry.IsMultiInstance ? entry.InstanceId : 0);
                if (_exact.TryAdd(key, entry) == false)
                    Debug.LogError(ViewService.LOG_PREFIX + $"{owner}: more than one entry for {entry}; the first one is used.");
            }
        }

        /// <summary>"Global" or the state id.</summary>
        public string Owner { get; }
        /// <summary>Views are injected from this container.</summary>
        public DiContainer Container { get; }
        /// <summary>Prefabs are loaded through this scope.</summary>
        public ContentScope Content { get; }
        /// <summary>The state, or null for the global registry.</summary>
        public GameStateContext State { get; }
        /// <summary>True for the global scope and the legacy scope (the ones that belong to no state).</summary>
        public bool IsGlobal => State == null;
        /// <summary>True for the legacy scope (<see cref="ViewService.AttachLegacy"/>).</summary>
        public bool IsLegacy { get; internal set; }
        /// <summary>Instantiates this scope's views instead of the service's instantiator (the legacy scope is synchronous).</summary>
        internal IViewInstantiator Instantiator { get; set; }
        public IReadOnlyList<ViewEntry> Entries => _entries;
        /// <summary>True once the scope started exiting; nothing new is created after that.</summary>
        public bool IsReleased { get; private set; }

        internal CancellationToken Lifetime => _lifetime.Token;
        internal Transform Group { get; set; }
        internal IEnumerable<ViewSlot> Slots => _slots.Values;

        /// <summary>The entry for a view type (and instance id, for multi-instance views), or null.</summary>
        public ViewEntry FindEntry(Type viewType, int? instanceId = null) =>
            TryResolve(viewType, instanceId, out var entry, out _, out _) ? entry : null;

        public override string ToString() => Owner;

        /// <summary>Finds the entry for <paramref name="requested"/>: an exact entry, an "any id" entry, or the first
        /// entry whose type is assignable to the requested one (for interfaces and base classes).</summary>
        internal bool TryResolve(Type requested, int? instanceId, out ViewEntry entry, out Type concreteType, out int id)
        {
            entry = null;
            concreteType = null;
            id = 0;
            if (requested == null)
                return false;

            if (TryResolveExact(requested, instanceId, out entry, out id))
            {
                concreteType = requested;
                return true;
            }

            if (requested.IsAbstract == false && requested.IsInterface == false)
                return false;

            foreach (var candidate in _entries)
            {
                var type = candidate.ViewType;
                if (requested.IsAssignableFrom(type) && TryResolveExact(type, instanceId, out entry, out id))
                {
                    concreteType = type;
                    return true;
                }
            }

            return false;
        }

        private bool TryResolveExact(Type type, int? instanceId, out ViewEntry entry, out int id)
        {
            var isMulti = typeof(IMultipleViewInstance).IsAssignableFrom(type);
            id = isMulti ? instanceId ?? 0 : 0;
            if (_exact.TryGetValue((type, id), out entry))
                return true;

            return isMulti && _anyId.TryGetValue(type, out entry);
        }

        internal ViewSlot GetSlot(ViewEntry entry, Type type, int id, ViewLayer layer, bool create)
        {
            var key = (type, id);
            if (_slots.TryGetValue(key, out var slot) || create == false)
                return slot;

            slot = new ViewSlot(this, entry, type, id, layer);
            _slots.Add(key, slot);
            return slot;
        }

        /// <summary>Adds a view that already exists (placed in a scene, not made by the service) with an instance.
        /// Returns null when the registry already has an entry or an instance for the view's type and id.</summary>
        internal ViewSlot AddExternal(IView view, ViewLayer layer, int id)
        {
            var type = view.GetType();
            var key = (type, id);
            if (_exact.ContainsKey(key) || _slots.ContainsKey(key))
                return null;

            var entry = new ViewEntry(type, layer);
            if (entry.IsMultiInstance)
                entry.WithInstanceId(id);

            _entries.Add(entry);
            _exact.Add(key, entry);
            var slot = new ViewSlot(this, entry, type, id, layer) { IsExternal = true };
            _slots.Add(key, slot);
            return slot;
        }

        internal void RemoveExternal(ViewSlot slot)
        {
            var key = (slot.ViewType, slot.InstanceId);
            if (_slots.TryGetValue(key, out var existing) && existing == slot)
                _slots.Remove(key);
            if (_exact.TryGetValue(key, out var entry) && entry == slot.Entry)
                _exact.Remove(key);
            _entries.Remove(slot.Entry);
        }

        internal bool TryTakePooled(ViewEntry entry, out PooledView pooled)
        {
            pooled = default;
            if (_pools.TryGetValue(entry, out var pool) == false)
                return false;

            while (pool.Count > 0)
            {
                pooled = pool.Pop();
                if (pooled.Instance != null)
                    return true;
            }

            return false;
        }

        internal bool TryPool(ViewEntry entry, PooledView pooled)
        {
            if (IsReleased || entry.AnyInstanceId == false || entry.PoolCapacity <= 0)
                return false;

            if (_pools.TryGetValue(entry, out var pool) == false)
                _pools.Add(entry, pool = new Stack<PooledView>());

            if (pool.Count >= entry.PoolCapacity)
                return false;

            pool.Push(pooled);
            return true;
        }

        internal IEnumerable<PooledView> DrainPools()
        {
            foreach (var pool in _pools.Values)
            {
                while (pool.Count > 0)
                    yield return pool.Pop();
            }
        }

        internal int PooledCount(ViewEntry entry) => _pools.TryGetValue(entry, out var pool) ? pool.Count : 0;

        /// <summary>Takes pooled instances whose variant isn't the one <paramref name="layout"/> selects out of the
        /// pools and adds them to <paramref name="removed"/> (created when needed). The caller destroys them.</summary>
        /// <returns>True when any were removed.</returns>
        internal bool RemoveStalePooled(ScreenLayout layout, ref List<PooledView> removed)
        {
            var any = false;
            foreach (var (entry, pool) in _pools)
            {
                if (pool.Count == 0)
                    continue;

                var target = ViewVariantSelector.Select(entry, layout);
                var stale = false;
                foreach (var pooled in pool)
                {
                    if (pooled.VariantIndex != target || pooled.Instance == null)
                    {
                        stale = true;
                        break;
                    }
                }

                if (stale == false)
                    continue;

                // Stack enumerates top first; push the kept ones back bottom first to keep their order
                var items = pool.ToArray();
                pool.Clear();
                for (int i = items.Length - 1; i >= 0; i--)
                {
                    if (items[i].VariantIndex == target && items[i].Instance != null)
                    {
                        pool.Push(items[i]);
                        continue;
                    }

                    (removed ??= new List<PooledView>()).Add(items[i]);
                    any = true;
                }
            }

            return any;
        }

        internal void BeginRelease()
        {
            if (IsReleased)
                return;

            IsReleased = true;
            if (_lifetime.IsCancellationRequested == false)
                _lifetime.Cancel();
        }

        internal void ClearSlots() => _slots.Clear();
    }

    /// <summary>A view instance with what it was made from: a hidden instance of an "any id" entry kept for reuse,
    /// or a new instance the service built and hasn't given to a slot yet.</summary>
    internal readonly struct PooledView
    {
        public readonly GameObject Instance;
        public readonly IView View;
        public readonly GameObject Prefab;
        public readonly int VariantIndex;
        public readonly Canvas Canvas;
        public readonly int OrderInLayer;

        public PooledView(GameObject instance, IView view, GameObject prefab, int variantIndex, Canvas canvas, int orderInLayer)
        {
            Instance = instance;
            View = view;
            Prefab = prefab;
            VariantIndex = variantIndex;
            Canvas = canvas;
            OrderInLayer = orderInLayer;
        }
    }

    /// <summary>One view (type + instance id) of a registry, with or without an instance.</summary>
    internal sealed class ViewSlot
    {
        public ViewSlot(ViewRegistry registry, ViewEntry entry, Type type, int id, ViewLayer layer)
        {
            Registry = registry;
            Entry = entry;
            ViewType = type;
            InstanceId = id;
            Layer = layer;
        }

        public ViewRegistry Registry { get; }
        public ViewEntry Entry { get; }
        public Type ViewType { get; }
        public int InstanceId { get; }
        /// <summary>The layer the view is shown on. Follows <see cref="ShowOptions.Layer"/>.</summary>
        public ViewLayer Layer { get; internal set; }
        /// <summary>The view was not made by the service (placed in a scene). The service never destroys it.</summary>
        public bool IsExternal { get; internal set; }

        public GameObject Instance { get; private set; }
        public IView View { get; private set; }
        /// <summary>The loaded prefab asset the instance was made from.</summary>
        public GameObject Prefab { get; private set; }
        public int VariantIndex { get; private set; } = -1;
        public Canvas Canvas { get; private set; }
        /// <summary>The prefab canvas's own sorting order, used as the order within the layer.</summary>
        public int OrderInLayer { get; private set; }

        /// <summary>Set while an instance is being created; everyone who needs it awaits this.</summary>
        public UniTaskCompletionSource<IView> Creating;
        /// <summary>The service showed it and hasn't hidden it since.</summary>
        public bool Shown;
        /// <summary>The service is hiding it right now (so the view's own "hidden" event is not taken as a self-hide).</summary>
        public bool HidingByService;
        public bool IsTransitionView;
        /// <summary>Data it was last shown with (non-null), for <c>Back</c> and for binding a rebuilt instance.</summary>
        public IViewData LastData;

        public bool HasInstance => Instance != null && View != null;

        public void SetInstance(GameObject instance, IView view, GameObject prefab, int variantIndex, Canvas canvas,
            int orderInLayer)
        {
            Instance = instance;
            View = view;
            Prefab = prefab;
            VariantIndex = variantIndex;
            Canvas = canvas;
            OrderInLayer = orderInLayer;
        }

        public PooledView ToPooled() => new(Instance, View, Prefab, VariantIndex, Canvas, OrderInLayer);

        public void ClearInstance()
        {
            Instance = null;
            View = null;
            Prefab = null;
            VariantIndex = -1;
            Canvas = null;
            Shown = false;
        }

        public override string ToString() =>
            Registry.Owner + "/" + ViewType.Name + (Entry.IsMultiInstance ? $"[{InstanceId}]" : "");
    }
}
