using Microsoft.TypeSpec.Generator.Customizations;

namespace Sample.Models
{
    [CodeGenSuppress("ResourceType")]
    public partial class AssociableResource
    {
        internal Details Properties { get; }
    }
}
