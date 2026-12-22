using System.Collections.Generic;
using External.Elements;

namespace Sample.Models
{
    public partial class ToolboxPolicies
    {
        public IList<DataFactoryElement<string>> Operators { get; }
    }
}
