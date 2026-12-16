using External;
using Sample.Models;

namespace Sample.Namespace
{
    public static partial class SampleNamespaceModelFactory
    {
        public static CompatibilityModel CompatibilityModel(Element<string> value) => default;
    }
}

namespace Sample.Models
{
    public partial class CompatibilityModel
    {
    }
}
