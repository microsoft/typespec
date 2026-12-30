#nullable disable

using Microsoft.TypeSpec.Generator.Customizations;

namespace Test;

[CodeGenSuppress("SuppressedMethod", typeof(UndefinedGeneratedType))]
public partial class UnresolvedSuppressionType
{
}
