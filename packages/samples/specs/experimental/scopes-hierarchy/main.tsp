enum AzureScopes {
  csharp,

  @Scopes.parent(AzureScopes.csharp)
  management,

  @Scopes.parent(AzureScopes.management)
  provisioning,

  python,
}

auto dec clientName(target: unknown, name: valueof string);

// Source order does not decide which value wins: the narrower scope wins.
// Parent scopes (`csharp`, `management`) are concrete and selectable views too.
// In the default program, conditioned metadata is unavailable by default.
@Scopes.name("ProvisioningWidget") when AzureScopes.provisioning
@Scopes.name("ManagementWidget") when AzureScopes.management
@Scopes.name("CsharpWidget") when AzureScopes.csharp
@Scopes.name("python_widget") when AzureScopes.python
@clientName("ProvisioningWidget") when AzureScopes.provisioning
@clientName("ManagementWidget") when AzureScopes.management
@clientName("CsharpWidget") when AzureScopes.csharp
@clientName("PythonWidget") when AzureScopes.python
@doc("Shared widget documentation.")
@doc("C# widget documentation.") when AzureScopes.csharp
model Widget {
  // Emitted identifier changes to `UserId` in C# while canonical/wire `user_id` stays intact.
  @Scopes.name("UserId") when AzureScopes.csharp
  user_id: string;
}

// Repeatable metadata (`@tag`) accumulates across active scopes instead of erasing unscoped tags.
@tag("common")
@tag("csharp") when AzureScopes.csharp
@tag("provisioning") when AzureScopes.provisioning
op getWidget(): Widget;
