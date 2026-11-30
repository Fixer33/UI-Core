using System;
using Core.Content;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace UI
{
    /// <summary>
    /// A content backend whose keys are the assets themselves: loading "loads" the object that is passed as the key
    /// and finishes at once. Used for the legacy scope, whose prefabs are direct references (not Addressables), so
    /// old projects don't have to move their view prefabs into Addressables.
    /// </summary>
    public sealed class DirectContentBackend : IContentBackend
    {
        public static readonly DirectContentBackend Instance = new();

        public IContentOperation Load<T>(object key) where T : Object => new DirectOperation(key as Object, key);

        public ISceneContentOperation LoadScene(object key, LoadSceneMode mode) =>
            throw new NotSupportedException("The direct content backend has no scenes.");

        private sealed class DirectOperation : IContentOperation
        {
            private readonly object _key;

            public DirectOperation(Object asset, object key)
            {
                Result = asset;
                _key = key;
            }

            public bool IsDone => true;
            public bool Succeeded => Result != null;
            public float Progress => 1f;
            public Object Result { get; }
            public string Error => Succeeded ? null : $"'{_key}' is not a loaded asset (the direct backend takes the asset itself as the key).";

            public void WhenDone(Action callback) => callback?.Invoke();

            public void Release()
            {
            }
        }
    }
}
