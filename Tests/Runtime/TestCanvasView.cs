using System;
using UI.ViewBases;

namespace UI.Editor.Tests.Views
{
    /// <summary>A real <see cref="UICanvasView"/> with instant visuals, to test hiding by canvas.</summary>
    public sealed class TestCanvasView : UICanvasView
    {
        public object CapturedState;
        public object RestoredState;

        protected override void ShowVisually(Action onComplete = null)
        {
            SetVisible(true);
            onComplete?.Invoke();
        }

        protected override void HideVisually(Action onComplete = null)
        {
            SetVisible(false);
            onComplete?.Invoke();
        }

        protected override void ShowInstantVisually() => SetVisible(true);
        protected override void HideInstantVisually() => SetVisible(false);

        protected override object CaptureState() => CapturedState;
        protected override void RestoreState(object state) => RestoredState = state;
    }
}
