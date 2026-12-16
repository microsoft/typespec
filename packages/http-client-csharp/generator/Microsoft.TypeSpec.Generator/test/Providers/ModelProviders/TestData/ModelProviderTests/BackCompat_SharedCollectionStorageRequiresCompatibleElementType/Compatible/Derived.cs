using System.Collections.Generic;
using External;

namespace Sample.Models
{
    public partial class Derived : Base
    {
        public new IList<Element<string>> Items { get; set; }
    }
}
