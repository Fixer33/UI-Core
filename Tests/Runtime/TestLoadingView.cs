namespace UI.Editor.Tests.Views
{
    public sealed class TestLoadingView : TestViewBase, ITransitionProgressView
    {
        public float Progress = -1f;

        public void SetProgress(float progress) => Progress = progress;
    }
}
