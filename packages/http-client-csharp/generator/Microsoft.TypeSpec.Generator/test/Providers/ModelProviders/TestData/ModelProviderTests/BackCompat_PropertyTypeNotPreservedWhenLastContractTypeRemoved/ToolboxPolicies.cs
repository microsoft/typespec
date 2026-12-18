namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public ContentFilterConfiguration ContentFilterConfiguration { get; set; }
    }

    // Because this is simulating the last contract compilation, we need to include the
    // ContentFilterConfiguration definition here as well.
    public partial class ContentFilterConfiguration
    {
    }
}
