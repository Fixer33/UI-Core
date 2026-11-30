namespace UI.Editor.Tests.Views
{
    public sealed class TestData : IViewData
    {
        public TestData(string text) => Text = text;
        public string Text { get; }
    }

    public sealed class TestBindableView : TestViewBase, IBindableView<TestData>
    {
        public TestData Bound;
        public int BindCount;

        public void Bind(TestData data)
        {
            Bound = data;
            BindCount++;
        }
    }
}
