using System;
using System.Collections.Generic;
using System.Threading;
using Core.States;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UI
{
    /// <summary>What <see cref="ViewService"/> needs from the project. <see cref="GlobalViewsModule"/> binds one;
    /// tests build it in code.</summary>
    public sealed class ViewServiceSettings
    {
        public ViewServiceSettings(UILayerSettings layers, IReadOnlyList<ViewEntry> globalViews = null,
            EventSystem eventSystemPrefab = null, string rootName = "UI")
        {
            Layers = layers;
            GlobalViews = globalViews ?? Array.Empty<ViewEntry>();
            EventSystemPrefab = eventSystemPrefab;
            RootName = string.IsNullOrEmpty(rootName) ? "UI" : rootName;
        }

        /// <summary>The project's UI layers. Null: only Default and Popup.</summary>
        public UILayerSettings Layers { get; }
        /// <summary>Views of the global scope (Loading, Blank, Paywall, ...).</summary>
        public IReadOnlyList<ViewEntry> GlobalViews { get; }
        /// <summary>Instantiated under the UI root when the scene has no EventSystem. Optional.</summary>
        public EventSystem EventSystemPrefab { get; }
        /// <summary>Name of the plain (no Canvas) root object the views are parented under.</summary>
        public string RootName { get; }
    }

    /// <summary>An instantiated view, as listed by <see cref="ViewService.GetInstances"/>. The rebuild on layout
    /// change compares <see cref="VariantIndex"/> with <see cref="ViewVariantSelector.Select(ViewEntry, Core.Layout.ScreenLayout)"/>.</summary>
    public readonly struct ViewInstanceInfo
    {
        public ViewInstanceInfo(IView view, ViewEntry entry, int instanceId, int variantIndex, ViewRegistry registry,
            ViewLayer layer, bool isShown)
        {
            View = view;
            Entry = entry;
            InstanceId = instanceId;
            VariantIndex = variantIndex;
            Registry = registry;
            Layer = layer;
            IsShown = isShown;
        }

        public IView View { get; }
        public ViewEntry Entry { get; }
        public int InstanceId { get; }
        /// <summary>Index of the variant in <see cref="ViewEntry.Variants"/> the instance was made from.</summary>
        public int VariantIndex { get; }
        public ViewRegistry Registry { get; }
        public ViewLayer Layer { get; }
        /// <summary>Shown by the service and not hidden since.</summary>
        public bool IsShown { get; }
    }

    /// <summary>Passed to the transition view when a state transition shows it.</summary>
    public sealed class StateTransitionViewData : IViewData
    {
        public StateTransitionViewData(StateTransition transition) => Transition = transition;

        public StateTransition Transition { get; }
    }

    /// <summary>One UI layer at runtime: its current view, back-stack and request queue.</summary>
    internal sealed class LayerState
    {
        private UniTaskCompletionSource _tail;

        public LayerState(ViewLayer layer) => Layer = layer;

        public ViewLayer Layer { get; }
        public ViewSlot Current;
        public readonly List<(ViewSlot slot, IViewData data)> BackStack = new();
        /// <summary>Requests waiting or running.</summary>
        public int Pending { get; private set; }

        /// <summary>
        /// Runs <paramref name="operation"/> after every request queued before it on this layer, in call order. No
        /// polling: each request awaits the one before it. A request cancelled while it waits is dropped without
        /// letting the next one start early.
        /// </summary>
        public async UniTask<T> Run<T>(Func<UniTask<T>> operation, CancellationToken ct)
        {
            var previous = _tail;
            var gate = new UniTaskCompletionSource();
            _tail = gate;
            Pending++;
            var started = false;
            try
            {
                if (previous != null)
                {
                    if (ct.CanBeCanceled)
                        await previous.Task.AttachExternalCancellation(ct);
                    else
                        await previous.Task;
                }

                ct.ThrowIfCancellationRequested();
                started = true;
                return await operation();
            }
            finally
            {
                Pending--;
                if (started || previous == null)
                    gate.TrySetResult();
                else
                    PassOnAfter(previous, gate).Forget();
            }
        }

        private static async UniTaskVoid PassOnAfter(UniTaskCompletionSource previous, UniTaskCompletionSource gate)
        {
            await previous.Task;
            gate.TrySetResult();
        }

        public void RemoveFromBackStack(ViewSlot slot)
        {
            for (int i = BackStack.Count - 1; i >= 0; i--)
            {
                if (BackStack[i].slot == slot)
                    BackStack.RemoveAt(i);
            }
        }

        public void RemoveFromBackStack(ViewRegistry registry)
        {
            for (int i = BackStack.Count - 1; i >= 0; i--)
            {
                if (BackStack[i].slot.Registry == registry)
                    BackStack.RemoveAt(i);
            }
        }
    }
}
