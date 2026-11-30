namespace UI
{
    /// <summary>
    /// A view type with several instances, told apart by an id. Show one with
    /// <c>IViewService.Show&lt;T&gt;(options: ShowOptions.ForInstance(id))</c>.
    /// </summary>
    public interface IMultipleViewInstance
    {
        public int GetMultipleViewId();

        /// <summary>Called by the view service when it creates or reuses (pools) an instance for <paramref name="id"/>,
        /// before the view is shown. Store it so <see cref="GetMultipleViewId"/> returns it.</summary>
        public void SetMultipleViewId(int id)
        {
        }
    }
}
