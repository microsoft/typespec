---
title: Package Manager
---

TypeSpec uses node package linking to manage dependencies. Any package manager that produce a `node_modules` directory should work:

- npm 7+. To update npm, run `npm install -g npm`
- pnpm
- yarn

:::caution
Yarn will not automatically install implicit peerDependencies. TypeSpec libraries rely on this. Watch for warnings for any missing dependencies.
:::

## Using pnpm with `tsp install`

Set `packageManager` in your `package.json` to pin a pnpm version:

```json
{
  "packageManager": "pnpm@12.26.0"
}
```

Then run `tsp install`. TypeSpec downloads and runs the configured version, so you don't need to install pnpm yourself. You can also specify a pnpm version range with `devEngines.packageManager`. If neither field specifies a package manager, `tsp install` uses npm.

On first use, pnpm 12 downloads its platform-specific executable when TypeSpec launches it.
