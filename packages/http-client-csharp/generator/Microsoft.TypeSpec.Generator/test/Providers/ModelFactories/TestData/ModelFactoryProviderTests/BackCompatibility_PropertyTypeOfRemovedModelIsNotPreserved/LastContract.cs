using Sample.Models;

namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public ContentFilterConfiguration ContentFilterConfiguration { get; set; }
    }

    public partial class ContentFilterConfiguration
    {
        public string Name { get; }
    }
}

namespace Sample.Namespace
{
    public static partial class SampleNamespaceModelFactory
    {
        public static ToolboxPolicies ToolboxPolicies(ContentFilterConfiguration contentFilterConfiguration = default)
        { }

        public static ContentFilterConfiguration ContentFilterConfiguration(string name = default)
        { }
    }
}
