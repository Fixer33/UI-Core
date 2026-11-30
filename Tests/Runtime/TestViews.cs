using System;
using System.Collections.Generic;
using UnityEngine;

namespace UI.Editor.Tests.Views
{
    /// <summary>
    /// A view for tests. Show completes at once unless <see cref="HoldShow"/> is set; then it waits for
    /// <see cref="CompleteShow"/>. Logs what happens to <see cref="Log"/>.
    /// </summary>
    public abstract class TestViewBase : MonoBehaviour, IView
    {
        public static readonly List<string> Log = new();

        [NonSerialized] public bool HoldShow;
        [NonSerialized] public bool HoldHide;
        /// <summary>Like a fading view: <see cref="IsVisible"/> is false from the start of a hide, not from its end.</summary>
        [NonSerialized] public bool InvisibleWhileHiding;
        /// <summary>Set on the "prefab" to tell instances of different variants apart.</summary>
        public string Marker;

        private Action _pendingShow;
        private Action _pendingHide;
        private bool _visible;

        public event EventHandler<ViewVisibilityArgs> VisibilityChanged;
        public bool IsInHierarchy => false;
        public GameObject GameObject => gameObject;
        bool IView.IsObjectAlive => this;

        public IViewData LastData { get; private set; }
        public bool ShowPending => _pendingShow != null;
        public bool HidePending => _pendingHide != null;

        public void Show(Action onComplete = null, Action onHide = null, IViewData data = null)
        {
            LastData = data;
            Log.Add($"show {Name}");
            _visible = true;
            _pendingShow = () =>
            {
                onComplete?.Invoke();
                VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(true));
            };
            if (HoldShow == false)
                CompleteShow();
        }

        public void CompleteShow()
        {
            var pending = _pendingShow;
            _pendingShow = null;
            pending?.Invoke();
        }

        public void Hide(Action onComplete = null)
        {
            Log.Add($"hide {Name}");
            if (InvisibleWhileHiding)
                _visible = false;
            _pendingHide = () =>
            {
                _visible = false;
                onComplete?.Invoke();
                VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(false));
            };
            if (HoldHide == false)
                CompleteHide();
        }

        public void CompleteHide()
        {
            var pending = _pendingHide;
            _pendingHide = null;
            pending?.Invoke();
        }

        public void ShowInstant(IViewData data = null)
        {
            LastData = data;
            Log.Add($"show instant {Name}");
            _visible = true;
            VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(true));
        }

        public void HideInstant()
        {
            _visible = false;
            VisibilityChanged?.Invoke(this, new ViewVisibilityArgs(false));
        }

        public bool IsVisible() => _visible;

        /// <summary>Hides itself, as a close button would.</summary>
        public void CloseItself() => Hide();

        private string Name => GetType().Name + (string.IsNullOrEmpty(Marker) ? "" : $"({Marker})");
    }
}
