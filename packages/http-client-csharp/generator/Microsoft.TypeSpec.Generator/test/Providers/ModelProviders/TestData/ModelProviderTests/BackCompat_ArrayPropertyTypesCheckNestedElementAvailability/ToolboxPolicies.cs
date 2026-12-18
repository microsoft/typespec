using System.Collections.Generic;

namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public List<Available>[] AvailableItems { get; set; }
        public List<Removed>[] RemovedItems { get; set; }
    }

    public partial class Available { }
    public partial class Removed { }
}
