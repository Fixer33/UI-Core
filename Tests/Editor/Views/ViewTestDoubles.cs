using System;
using System.Collections.Generic;
using System.Threading;
using Core.Content;
using Core.Layout;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace UI.Editor.Tests.Views
{
    /// <summary>"Loads" prefabs registered by GUID, synchronously, and counts releases. No content build needed.</summary>
    public sealed class FakeViewContentBackend : IContentBackend
    {
        private readonly Dictionary<string, GameObject> _prefabs = new();

        public readonly List<FakeViewLoad> Loads = new();

        /// <summary>When set, loads stay pending until <see cref="FakeViewLoad.Finish"/> is called.</summary>
        public bool Hold { get; set; }

        public AssetReferenceGameObject Register(GameObject prefab)
        {
            var guid = Guid.NewGuid().ToString("N");
            _prefabs[guid] = prefab;
            return new AssetReferenceGameObject(guid);
        }

        public IContentOperation Load<T>(object key) where T : Object
        {
            var guid = key is AssetReference reference ? reference.AssetGUID : key?.ToString();
            _prefabs.TryGetValue(guid ?? "", out var prefab);
            var load = new FakeViewLoad(prefab, guid);
            Loads.Add(load);
            if (Hold == false)
                load.Finish();
            return load;
        }

        public ISceneContentOperation LoadScene(object key, LoadSceneMode mode) =>
            throw new NotSupportedException("No scenes in view tests.");

        /// <summary>Loads of this prefab that were not released.</summary>
        public int HeldCount(GameObject prefab)
        {
            var count = 0;
            foreach (var load in Loads)
            {
                if (load.Prefab == prefab && load.ReleaseCount == 0)
                    count++;
            }

            return count;
        }
    }

    public sealed class FakeViewLoad : IContentOperation
    {
        private Action _done;

        public FakeViewLoad(GameObject prefab, string guid)
        {
            Prefab = prefab;
            Guid = guid;
        }

        public GameObject Prefab { get; }
        public string Guid { get; }
        public int ReleaseCount { get; private set; }
        public bool IsDone { get; private set; }
        public bool Succeeded => IsDone && Prefab != null;
        public float Progress => IsDone ? 1f : 0f;
        public Object Result => Succeeded ? Prefab : null;
        public string Error => Prefab == null ? $"No prefab for {Guid}" : null;

        public void Finish()
        {
            IsDone = true;
            var done = _done;
            _done = null;
            done?.Invoke();
        }

        public void WhenDone(Action callback)
        {
            if (IsDone)
                callback();
            else
                _done += callback;
        }

        public void Release() => ReleaseCount++;
    }

    /// <summary>Instantiates synchronously (Edit Mode has no player loop for InstantiateAsync).</summary>
    public sealed class SyncViewInstantiator : IViewInstantiator
    {
        public int Instantiated { get; private set; }
        public int Destroyed { get; private set; }

        public UniTask<GameObject> InstantiateAsync(GameObject prefab, Transform parent, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Instantiated++;
            return UniTask.FromResult(Object.Instantiate(prefab, parent, false));
        }

        public void Destroy(GameObject instance)
        {
            if (instance == null)
                return;
            Destroyed++;
            Object.DestroyImmediate(instance);
        }
    }

    public sealed class FakeLayoutService : IScreenLayoutService
    {
        public FakeLayoutService(int width, int height, Core.Utilities.PlatformSpecification platform) =>
            Current = Layout(width, height, platform);

        public ScreenLayout Current { get; private set; }
        public event Action<ScreenLayout, ScreenLayout> LayoutChanged;

        public void Set(int width, int height)
        {
            var old = Current;
            Current = Layout(width, height, old.Platform);
            LayoutChanged?.Invoke(old, Current);
        }

        public void Refresh()
        {
        }

        public static ScreenLayout Layout(int width, int height, Core.Utilities.PlatformSpecification platform) =>
            new(new Vector2Int(width, height), new Rect(0, 0, width, height), platform);
    }
}
