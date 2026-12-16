namespace PatchVice
{
    using System.Windows.Forms;

    // The body of a page that is not built yet: a card with what is coming. The real pages derive from ToolPage directly.
    public abstract class PlaceholderPage : ToolPage
    {
        // One sentence about what the page will do.
        protected abstract string Planned { get; }

        protected PlaceholderPage()
        {
            PageStack stack = new PageStack();
            Label what = LocalUi.Muted(Planned);
            stack.Add(Parts.CardOf("Coming in this build", what));
            Body.Controls.Add(stack);
        }
    }
}
