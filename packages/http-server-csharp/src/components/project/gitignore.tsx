import { SourceFile, type Children } from "@alloy-js/core";

/**
 * Renders a .gitignore next to the project file so `dotnet build` output isn't committed.
 */
export function GitIgnore(): Children {
  return (
    <SourceFile filetype="gitignore" path=".gitignore">
      {"bin/\nobj/"}
    </SourceFile>
  );
}
