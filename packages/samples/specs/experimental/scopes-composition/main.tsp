import "@typespec/http";
import "@typespec/versioning";
using Http;
using Versioning;

@service
@versioned(Versions)
namespace Example;

enum Versions {
  v1,
  v2,
}

enum Clients {
  csharp,

  @Scopes.parent(Clients.csharp)
  mgmt,

  @Scopes.parent(Clients.mgmt)
  provisioning,

  python,
}

auto dec clientName(target: unknown, name: valueof string);

// `when` attaches scoped metadata without mutating canonical types or wire names.
// Read-only version predicates (`since`/`before`) compose with `@versioned` projections.
@Scopes.name("CsharpWidget") when Clients.csharp
@Scopes.name("ProvisioningWidget") when Clients.provisioning & since(Versions.v2)
@clientName("CsharpWidget") when Clients.csharp
@clientName("ProvisioningWidget") when Clients.provisioning & since(Versions.v2)
@clientName("widget") when Clients.python
@doc("Widget model.")
@doc("C# widget in v1.") when Clients.csharp & before(Versions.v2)
@doc("C# widget in v2+.") when Clients.csharp & since(Versions.v2)
model Widget {
  @visibility(Lifecycle.Read)
  id: string;

  @visibility(Lifecycle.Create, Lifecycle.Update)
  secret: string;

  @renamedFrom(Versions.v2, "oldValue")
  @typeChangedFrom(Versions.v2, int32)
  @madeOptional(Versions.v2)
  @Scopes.name("CurrentValue") when Clients.csharp
  value?: string;
}

// OpenAPI3 emits the exact canonical versioned contract (v1 and v2), unaffected by client scopes.
// In the Scope explorer, compare Versions=v1/v2 with csharp, mgmt, provisioning, and python.
@get
@tag("widgets")
@tag("dotnet") when Clients.csharp
op getWidget(@query id: string): Widget;
