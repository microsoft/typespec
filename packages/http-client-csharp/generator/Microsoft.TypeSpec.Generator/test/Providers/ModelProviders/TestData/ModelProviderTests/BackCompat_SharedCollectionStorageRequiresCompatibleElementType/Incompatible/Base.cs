using System.Collections.Generic;
using External;

namespace Sample.Models
{
    public partial class Base
    {
        public IReadOnlyList<Element<string>> Items { get; }
    }
}
