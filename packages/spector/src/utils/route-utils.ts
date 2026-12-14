/**
 * Utilities to validate that the `uri` declared in a `mockapi.ts` mock API definition is
 * consistent with the route the generated client actually calls (the operation's HTTP route).
 *
 * The mock server serves requests on the `uri` from `mockapi.ts`, while generated clients call
 * the route resolved from `main.tsp`. If they diverge the generated client gets a 404 at runtime,
 * so we want CI to detect such a mismatch.
 *
 * The comparison is intentionally tolerant so it never produces false positives on legitimate
 * specs:
 * - The server endpoint portion of the `uri` is ignored. It is configured by the client at
 *   runtime and may legitimately differ from the spec's `@server` template (e.g. a multi-version
 *   service whose mock serves several `client:vN` endpoints). Only the operation route portion is
 *   compared.
 * - Route template parameters (`{param}`) are treated as wildcards because the concrete value is
 *   unknown. A whole-segment parameter may also span multiple uri segments or be absent to account
 *   for reserved/path expansions (e.g. ARM `{resourceUri}` scopes, `{+param}`).
 * - Trailing slashes and query strings are ignored.
 */

// Match path-to-regexp v8 parameter identifier characters.
const ROUTE_PARAM_NAME = /^([$_\p{ID_Start}][$\u200c\u200d\p{ID_Continue}]*)/u;
const URL_ORIGIN = /^([a-zA-Z][a-zA-Z\d+.-]*:\/\/[^/?#]*)/;

function splitMockApiPath(uri: string): { origin: string; path: string; query: string } {
  const originMatch = URL_ORIGIN.exec(uri);
  const origin = originMatch ? originMatch[1] : "";
  const remainder = uri.slice(origin.length);
  const queryIndex = remainder.indexOf("?");
  return {
    origin,
    path: queryIndex === -1 ? remainder : remainder.slice(0, queryIndex),
    query: queryIndex === -1 ? "" : remainder.slice(queryIndex),
  };
}

function transformMockApiPath(
  path: string,
  pathParams: Record<string, unknown> | undefined,
  mode: "escape" | "resolve",
): string {
  let result = "";
  let hasContentBefore = false;
  let i = 0;

  while (i < path.length) {
    const ch = path[i];
    if (ch === "\\") {
      if (i + 1 < path.length) {
        // Keep existing escapes when registering Express routes; strip `\:` when sending client requests.
        result += mode === "resolve" && path[i + 1] === ":" ? ":" : ch + path[i + 1];
        i += 2;
      } else {
        result += ch;
        i += 1;
      }
      hasContentBefore = true;
      continue;
    }

    if (ch === "/") {
      result += ch;
      hasContentBefore = false;
      i += 1;
      continue;
    }

    if (ch === "{" || ch === "}") {
      // Express 5 optional group braces do not count as literal segment prefix before `:name`.
      result += ch;
      i += 1;
      continue;
    }

    if (ch === ":") {
      const match = ROUTE_PARAM_NAME.exec(path.slice(i + 1));
      if (match) {
        const name = match[1];
        const hasDeclaredParam = pathParams !== undefined && Object.hasOwn(pathParams, name);
        if (mode === "escape") {
          result += hasContentBefore && !hasDeclaredParam ? `\\:${name}` : `:${name}`;
        } else {
          result += hasDeclaredParam ? String(pathParams[name]) : `:${name}`;
        }
        hasContentBefore = true;
        i += 1 + name.length;
        continue;
      }
    }

    result += ch;
    hasContentBefore = true;
    i += 1;
  }

  return result;
}

/**
 * Escape mid-segment `:name` patterns that are not declared in `request.pathParams` so Express
 * treats action suffixes like `/translations:start` as literal path text rather than parameters.
 */
export function escapeLiteralMidSegmentColons(
  uri: string,
  pathParams?: Record<string, unknown>,
): string {
  const { origin, path, query } = splitMockApiPath(uri);
  return origin + transformMockApiPath(path, pathParams, "escape") + query;
}

/**
 * Substitute declared `request.pathParams` tokens and unescape `\:` sequences for `server-test`
 * calls without modifying literal colon suffixes such as `:identify` when only `id` is supplied.
 */
export function resolveMockApiUrl(url: string, pathParams?: Record<string, unknown>): string {
  const { origin, path, query } = splitMockApiPath(url);
  return origin + transformMockApiPath(path, pathParams, "resolve") + query;
}

/**
 * Normalize a mock API `uri` so it can be compared against a spec route.
 *
 * - Drops any query string (routes are compared on their path only).
 * - Removes backslash escapes (e.g. `\:` used to escape `:` for the express router).
 */
export function normalizeMockApiUri(uri: string): string {
  return uri.split("?")[0].replace(/\\(.)/g, "$1");
}

/**
 * Split a route/uri into path segments on `/`, ignoring any `/` that appears inside a URI template
 * expression (e.g. the `/` in `record{/param}`).
 */
function splitSegments(path: string): string[] {
  const segments: string[] = [];
  let current = "";
  let depth = 0;
  for (const char of path) {
    if (char === "{") {
      depth++;
      current += char;
    } else if (char === "}") {
      if (depth > 0) {
        depth--;
      }
      current += char;
    } else if (char === "/" && depth === 0) {
      segments.push(current);
      current = "";
    } else {
      current += char;
    }
  }
  segments.push(current);
  return segments;
}

/** Split into path segments dropping the leading (leading `/`) and trailing (trailing `/`) empties. */
function toSegments(path: string): string[] {
  const segments = splitSegments(path);
  while (segments.length > 0 && segments[0] === "") {
    segments.shift();
  }
  while (segments.length > 0 && segments[segments.length - 1] === "") {
    segments.pop();
  }
  return segments;
}

/**
 * Number of path segments contributed by a service `@server` url. These segments are part of the
 * endpoint the client configures, not the operation route, so they are skipped when comparing a
 * mock uri against an operation route.
 */
export function getServerPathPrefixSegmentCount(serverUrl: string | undefined): number {
  if (!serverUrl) {
    return 0;
  }
  let path: string;
  if (serverUrl.includes("{endpoint}")) {
    path = serverUrl.split("{endpoint}")[1] ?? "";
  } else if (serverUrl.includes("localhost:3000")) {
    path = serverUrl.split("localhost:3000")[1] ?? "";
  } else {
    try {
      path = new URL(serverUrl).pathname;
    } catch {
      path = "";
    }
  }
  return toSegments(path.split("?")[0]).length;
}

function escapeLiteral(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

/** Build a regex pattern for a single segment that may embed template params (e.g. `primitive{param}`). */
function segmentPattern(segment: string): string {
  let pattern = "";
  let i = 0;
  while (i < segment.length) {
    if (segment[i] === "{") {
      const end = segment.indexOf("}", i);
      // The parameter value is unknown. Allow it to span the rest of the segment (and, for
      // path/reserved expansions, into following segments) without crossing a query string.
      pattern += "[^?]*?";
      i = end === -1 ? segment.length : end + 1;
    } else {
      pattern += escapeLiteral(segment[i]);
      i++;
    }
  }
  return pattern;
}

function buildRouteRegExp(routePath: string): RegExp {
  const segments = toSegments(routePath.split("?")[0]);
  let pattern = "";
  for (const segment of segments) {
    if (/^\{[^}]*\}$/.test(segment)) {
      // Whole-segment parameter: optional and may span several uri segments to account for
      // reserved/path expansions (e.g. ARM `{resourceUri}` scopes, `{+param}`).
      pattern += "(?:/[^?]+?)?";
    } else {
      pattern += "/" + segmentPattern(segment);
    }
  }
  if (pattern === "") {
    pattern = "/?";
  }
  // Allow the uri to carry extra trailing segments that are not part of the operation route (e.g.
  // server-driven pagination continuation pages like `.../link/nextPage` that the mock serves but
  // that are not declared operations in the spec).
  return new RegExp(`^${pattern}(?:/[^?]+)*/?$`);
}

/**
 * Check whether a mock API `uri` is consistent with an operation's HTTP `routePath`.
 *
 * @param routePath The server-relative route resolved from the spec (e.g. from `getAllHttpServices`).
 * @param uri The `uri` declared in the mock api.
 * @param serverPrefixSegmentCount Number of leading uri segments contributed by the `@server` url,
 *   which are skipped before comparing (see {@link getServerPathPrefixSegmentCount}).
 */
export function isMockApiUriConsistentWithRoute(
  routePath: string,
  uri: string,
  serverPrefixSegmentCount = 0,
): boolean {
  const uriSegments = toSegments(normalizeMockApiUri(uri));
  if (uriSegments.length < serverPrefixSegmentCount) {
    return false;
  }
  const remainder = "/" + uriSegments.slice(serverPrefixSegmentCount).join("/");
  return buildRouteRegExp(routePath).test(remainder);
}
