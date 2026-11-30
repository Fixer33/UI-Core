using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UI
{
    /// <summary>
    /// Instantiates view prefabs for the view service. The default uses <c>Object.InstantiateAsync</c> in Play Mode;
    /// tests bind one that instantiates synchronously.
    /// </summary>
    public interface IViewInstantiator
    {
        /// <summary>Instantiates <paramref name="prefab"/> under <paramref name="parent"/>. On cancellation nothing is
        /// left behind.</summary>
        UniTask<GameObject> InstantiateAsync(GameObject prefab, Transform parent, CancellationToken ct);

        /// <summary>Destroys an instance (immediately outside Play Mode).</summary>
        void Destroy(GameObject instance);
    }

    /// <summary>
    /// Plain <c>Object.Instantiate</c>, finishing at once. The legacy scope uses it so the views of an old
    /// <c>UIInstaller</c> exist as soon as the container is resolved, as they did when the installer ran.
    /// </summary>
    public sealed class SynchronousViewInstantiator : IViewInstantiator
    {
        public static readonly SynchronousViewInstantiator Instance = new();

        public UniTask<GameObject> InstantiateAsync(GameObject prefab, Transform parent, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return UniTask.FromResult(Object.Instantiate(prefab, parent, false));
        }

        public void Destroy(GameObject instance) => AsyncViewInstantiator.Instance.Destroy(instance);
    }

    /// <summary>
    /// <c>Object.InstantiateAsync</c> in Play Mode, so big views are integrated across frames; plain
    /// <c>Object.Instantiate</c> outside Play Mode, where there is no player loop to finish an async instantiation.
    /// </summary>
    public sealed class AsyncViewInstantiator : IViewInstantiator
    {
        public static readonly AsyncViewInstantiator Instance = new();

        public async UniTask<GameObject> InstantiateAsync(GameObject prefab, Transform parent, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Application.isPlaying == false)
                return Object.Instantiate(prefab, parent, false);

            var operation = Object.InstantiateAsync(prefab, parent);
            if (operation.isDone == false)
            {
                var done = new UniTaskCompletionSource();
                operation.completed += _ => done.TrySetResult();
                try
                {
                    if (ct.CanBeCanceled)
                        await done.Task.AttachExternalCancellation(ct);
                    else
                        await done.Task;
                }
                catch (OperationCanceledException)
                {
                    operation.Cancel();
                    // A cancelled operation may still have finished; nothing must be left behind
                    operation.completed += _ => DestroyAll(operation.Result);
                    throw;
                }
            }

            var result = operation.Result;
            if (result == null || result.Length == 0 || result[0] == null)
                throw new InvalidOperationException($"Instantiating '{prefab.name}' produced nothing.");

            return result[0];
        }

        public void Destroy(GameObject instance)
        {
            if (instance == null)
                return;

            if (Application.isPlaying)
                Object.Destroy(instance);
            else
                Object.DestroyImmediate(instance);
        }

        private static void DestroyAll(GameObject[] instances)
        {
            if (instances == null)
                return;

            foreach (var instance in instances)
            {
                if (instance != null)
                    Object.Destroy(instance);
            }
        }
    }
}
