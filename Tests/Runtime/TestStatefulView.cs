namespace UI.Editor.Tests.Views
{
    /// <summary>A bindable view with UI-local state, for rebuild tests.</summary>
    public sealed class TestStatefulView : TestViewBase, IBindableView<TestData>, ICapturableViewState
    {
        public TestData Bound;
        public int BindCount;
        /// <summary>What <see cref="Capture"/> returns.</summary>
        public object State;
        public object Restored;
        public int RestoreCount;

        public void Bind(TestData data)
        {
            Bound = data;
            BindCount++;
        }

        public object Capture() => State;

        public void Restore(object state)
        {
            Restored = state;
            RestoreCount++;
        }
    }
}
