import { describe, expect, it } from "vitest";
import {
  escapeLiteralMidSegmentColons,
  getServerPathPrefixSegmentCount,
  isMockApiUriConsistentWithRoute,
  normalizeMockApiUri,
  resolveMockApiUrl,
} from "./route-utils.js";

describe("escapeLiteralMidSegmentColons", () => {
  it.each([
    ["/translations:start", "/translations\\:start"],
    ["/translations:start-with-path", "/translations\\:start-with-path"],
    ["/translations:开始", "/translations\\:开始"],
    ["/files:ext/items:action", "/files\\:ext/items\\:action"],
    ["/users/:id:export", "/users/:id\\:export"],
    ["/items/:id", "/items/:id"],
    ["/{:id}", "/{:id}"],
    ["/optional{/:id}", "/optional{/:id}"],
    ["/items{:id}", "/items{\\:id}"],
    ["/{prefix:id}", "/{prefix\\:id}"],
    ["/translations\\:start", "/translations\\:start"],
    ["/items?redirect=translations:start", "/items?redirect=translations:start"],
    ["/translations:start?redirect=files:ext", "/translations\\:start?redirect=files:ext"],
  ])("escapes literal mid-segment colons in %s", (uri, expected) => {
    expect(escapeLiteralMidSegmentColons(uri)).toBe(expected);
  });

  it("preserves intentional mid-segment parameters with supplied test values", () => {
    expect(escapeLiteralMidSegmentColons("/files:ext", { ext: ".json" })).toBe("/files:ext");
    expect(escapeLiteralMidSegmentColons("/files:exté", { exté: ".json" })).toBe("/files:exté");
    expect(escapeLiteralMidSegmentColons("/files:ext/items:action", { ext: ".json" })).toBe(
      "/files:ext/items\\:action",
    );
  });

  it("requires an exact own key, even when its value is undefined", () => {
    expect(escapeLiteralMidSegmentColons("/files:extension", { ext: ".json" })).toBe(
      "/files\\:extension",
    );
    expect(escapeLiteralMidSegmentColons("/files:ext", { ext: undefined })).toBe("/files:ext");
    expect(escapeLiteralMidSegmentColons("/files:toString", {})).toBe("/files\\:toString");
  });
});

describe("resolveMockApiUrl", () => {
  it("substitutes exact parameter tokens without corrupting literal action suffixes", () => {
    expect(resolveMockApiUrl("http://localhost:3000/:id/items:identify", { id: "123" })).toBe(
      "http://localhost:3000/123/items:identify",
    );
    expect(resolveMockApiUrl("http://localhost:3000/files:exté", { exté: ".json" })).toBe(
      "http://localhost:3000/files.json",
    );
    expect(resolveMockApiUrl("http://localhost:3000/items/:id\\:id", { id: "123" })).toBe(
      "http://localhost:3000/items/123:id",
    );
  });
});

describe("normalizeMockApiUri", () => {
  it("drops the query string", () => {
    expect(normalizeMockApiUri("/foo/bar?baz=1")).toBe("/foo/bar");
  });

  it("removes backslash escapes", () => {
    expect(normalizeMockApiUri("/versioning/removed/api-version\\:v1/v3")).toBe(
      "/versioning/removed/api-version:v1/v3",
    );
  });
});

describe("getServerPathPrefixSegmentCount", () => {
  it("returns 0 for an undefined server", () => {
    expect(getServerPathPrefixSegmentCount(undefined)).toBe(0);
  });

  it("returns 0 for the default localhost server", () => {
    expect(getServerPathPrefixSegmentCount("http://localhost:3000")).toBe(0);
  });

  it("returns 0 for a bare host server (e.g. ARM)", () => {
    expect(getServerPathPrefixSegmentCount("https://management.azure.com")).toBe(0);
  });

  it("counts the path segments after an {endpoint} template", () => {
    expect(
      getServerPathPrefixSegmentCount(
        "{endpoint}/resiliency/service-driven/client:v2/service:{serviceDeploymentVersion}/api-version:{apiVersion}",
      ),
    ).toBe(5);
  });

  it("counts the path segments after localhost:3000", () => {
    expect(getServerPathPrefixSegmentCount("http://localhost:3000/my/prefix")).toBe(2);
  });
});

describe("isMockApiUriConsistentWithRoute", () => {
  it("matches identical routes", () => {
    expect(
      isMockApiUriConsistentWithRoute("/parameters/basic/simple", "/parameters/basic/simple"),
    ).toBe(true);
  });

  it("detects a mismatch in a literal segment", () => {
    // A literal route segment must match exactly: `dollarSign` (camelCase) must not be considered
    // consistent with a `dollar-sign` (kebab-case) uri.
    expect(
      isMockApiUriConsistentWithRoute(
        "/parameters/query/special-char/dollarSign",
        "/parameters/query/special-char/dollar-sign",
      ),
    ).toBe(false);
  });

  it("detects swapped routes", () => {
    expect(isMockApiUriConsistentWithRoute("/routes/fixed", "/routes/in-interface/fixed")).toBe(
      false,
    );
  });

  it("treats whole-segment template expressions as wildcards", () => {
    expect(
      isMockApiUriConsistentWithRoute(
        "/routes/path/template-only/{param}",
        "/routes/path/template-only/a",
      ),
    ).toBe(true);
  });

  it("matches template expressions embedded in a segment", () => {
    expect(
      isMockApiUriConsistentWithRoute(
        "/routes/path/simple/standard/primitive{param}",
        "/routes/path/simple/standard/primitivea",
      ),
    ).toBe(true);
  });

  it("matches path expansion template expressions that expand to extra segments", () => {
    expect(
      isMockApiUriConsistentWithRoute(
        "/routes/path/path/standard/primitive{param}",
        "/routes/path/path/standard/primitive/a",
      ),
    ).toBe(true);
  });

  it("detects a uri that is missing a trailing literal segment present in the route", () => {
    expect(isMockApiUriConsistentWithRoute("/parameters/basic/simple", "/parameters/basic")).toBe(
      false,
    );
  });

  it("ignores trailing slashes", () => {
    expect(
      isMockApiUriConsistentWithRoute(
        "/azure/special-headers/x-ms-client-request-id/",
        "/azure/special-headers/x-ms-client-request-id",
      ),
    ).toBe(true);
  });

  it("ignores the query string of both the route and the uri", () => {
    expect(
      isMockApiUriConsistentWithRoute(
        "/routes/query/query-continuation/standard/primitive?fixed=true",
        "/routes/query/query-continuation/standard/primitive?fixed=true&param=a",
      ),
    ).toBe(true);
  });

  it("matches routes containing escaped characters in the uri", () => {
    expect(
      isMockApiUriConsistentWithRoute(
        "/versioning/removed/api-version:{version}/v3",
        "/versioning/removed/api-version\\:v1/v3",
      ),
    ).toBe(true);
  });

  describe("with a server path prefix", () => {
    // Resiliency service-driven: the api-version/client/service version segments come from the
    // `@server` url and may legitimately differ from the mock uri (e.g. client:v1 vs client:v2).
    const serverPrefix = getServerPathPrefixSegmentCount(
      "{endpoint}/resiliency/service-driven/client:v2/service:{serviceDeploymentVersion}/api-version:{apiVersion}",
    );

    it("skips the server prefix segments before comparing", () => {
      expect(
        isMockApiUriConsistentWithRoute(
          "/add-optional-param/from-none",
          "/resiliency/service-driven/client\\:v1/service\\:v1/api-version\\:v1/add-optional-param/from-none",
          serverPrefix,
        ),
      ).toBe(true);
    });

    it("still detects a mismatch in the operation route after the server prefix", () => {
      expect(
        isMockApiUriConsistentWithRoute(
          "/add-optional-param/from-none",
          "/resiliency/service-driven/client\\:v2/service\\:v2/api-version\\:v2/add-operation",
          serverPrefix,
        ),
      ).toBe(false);
    });
  });

  describe("ARM routes", () => {
    it("matches a fully resolved ARM tracked resource route", () => {
      expect(
        isMockApiUriConsistentWithRoute(
          "/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Azure.ResourceManager.Resources/topLevelTrackedResources/{topLevelTrackedResourceName}",
          "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/test-rg/providers/Azure.ResourceManager.Resources/topLevelTrackedResources/top",
        ),
      ).toBe(true);
    });

    it("matches an extension resource route whose {resourceUri} spans several scope segments", () => {
      const route =
        "/{resourceUri}/providers/Azure.ResourceManager.Resources/extensionsResources/{extensionsResourceName}";
      expect(
        isMockApiUriConsistentWithRoute(
          route,
          "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/test-rg/providers/Azure.ResourceManager.Resources/extensionsResources/extension",
        ),
      ).toBe(true);
      expect(
        isMockApiUriConsistentWithRoute(
          route,
          "/providers/Azure.ResourceManager.Resources/extensionsResources/extension",
        ),
      ).toBe(true);
    });
  });
});
