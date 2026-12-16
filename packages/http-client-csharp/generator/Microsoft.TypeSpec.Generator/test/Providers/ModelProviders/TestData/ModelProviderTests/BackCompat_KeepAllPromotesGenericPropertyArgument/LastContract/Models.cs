using External;

namespace Sample.Models
{
    public partial class Dependency { }

    public partial class Container
    {
        public Element<Dependency> Value { get; }
    }
}
