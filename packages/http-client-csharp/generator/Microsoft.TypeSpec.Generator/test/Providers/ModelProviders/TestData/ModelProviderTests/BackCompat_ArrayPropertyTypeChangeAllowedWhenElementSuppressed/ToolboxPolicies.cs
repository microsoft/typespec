using System.Collections.Generic;

namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public Removed[] Direct { get; set; }
        public List<Removed>[] Nested { get; set; }
        public OtherRemoved[] Unsuppressed { get; set; }
    }

    public partial class Removed { }
    public partial class OtherRemoved { }
}
