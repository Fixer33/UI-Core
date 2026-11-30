namespace UI.Editor.Tests.Views
{
    public sealed class TestMultiView : TestViewBase, IMultipleViewInstance
    {
        public int Id;

        public int GetMultipleViewId() => Id;

        public void SetMultipleViewId(int id) => Id = id;
    }
}
