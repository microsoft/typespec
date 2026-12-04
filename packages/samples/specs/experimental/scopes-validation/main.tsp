enum Clients {
  csharp,
  python,
}

enum Stages {
  preview,
  stable,
}

auto dec label(target: unknown, value: valueof string);

@Scopes.name("CsharpWidget") when Clients.csharp
@label("csharp") when Clients.csharp
@label("python") when Clients.python
model Widget {
  id: string;
}

// Uncomment both: these overlap on Clients.csharp + Stages.preview with no winner.
// @label("Csharp") when Clients.csharp
// @label("Preview") when Stages.preview
// model Ambiguous {}

// Uncomment: wire/structural decorators cannot be conditioned with `when`.
// model InvalidWire {
//   @encodedName("application/json", "userId") when Clients.csharp
//   user_id: string;
// }

// Uncomment: `since`/`before` require an ordered (versioning) axis, not a plain enum.
// @doc("bad range") when since(Clients.csharp)
// model InvalidRange {}

// Uncomment: visibility classes are contextual projections, not scope axes.
// model InvalidVisibility {
//   @doc("read") when Lifecycle.Read
//   id: string;
// }

// Uncomment: decorator arguments are validated even when no emitter selects that scope.
// @label(123) when Clients.python
// model InvalidArgument {}
