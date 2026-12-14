using System.Collections.Generic;

namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public IReadOnlyList<ContentFilterConfiguration> Items { get; }
        public IReadOnlyDictionary<string, ContentFilterConfiguration> MoreItems { get; }
    }

    // Because this is simulating the last contract compilation, we need to include the
    // ContentFilterConfiguration definition here as well.
    public partial class ContentFilterConfiguration
    {
    }
}
