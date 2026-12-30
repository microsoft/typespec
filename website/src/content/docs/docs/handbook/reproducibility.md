---
title: Reproducibility
---

A crucial aspect of service definition is ensuring consistent output over time. This is important in scenarios such as:

- An update to a dependency or sub-dependency introduces an unexpected breaking change.
- Updates to a new version of a service should not impact older versions.
- Modifications are made to the TypeSpec specification.

These issues can be mitigated with a few precautionary measures:

## 1. Defend against dependency changes

Commit your package manager's lockfile to source control. It records exact dependency versions so future installs can reproduce them.

By default, `tsp install` uses npm, which writes `package-lock.json`. If you [configure pnpm](./package-manager.md#using-pnpm-with-tsp-install), it writes `pnpm-lock.yaml` instead. To check that the lockfile is in sync with `package.json` in CI, use `npm ci` or `pnpm install --frozen-lockfile`, respectively.

## 2. Work with multiple versions of a service

TypeSpec provides a library `@typespec/versioning` that can be used to describe changes to a service or library over time. Using this will ensure that a service can evolve while keeping track of the changes and allowing emitters to see the service representation at different versions.

[See versioning docs](../libraries/versioning/reference/index.mdx)

## 3. Change to the TypeSpec spec

If you don't directly control the spec, you might still want to make sure you remember which exact definition was used.
Using version control and pinning to a specific commit SHA will ensure that the spec will remain exactly as it was.

## Summary

1. Commit your package manager's lockfile
2. Use [versioning library](../libraries/versioning/reference/index.mdx)
3. Keep track of commit IDs
