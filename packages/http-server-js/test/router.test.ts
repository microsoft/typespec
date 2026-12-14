import type * as http from "node:http";
import { describe, expect, it, vi } from "vitest";
import {
  createPolicyChain,
  createPolicyChainForRoute,
  type HttpContext,
  type Policy,
} from "../src/helpers/router.js";

function createMockContext(url = "/test"): HttpContext {
  return {
    request: { url, headers: {} } as http.IncomingMessage,
    response: { end: vi.fn() } as unknown as http.ServerResponse,
    errorHandlers: {
      onRequestNotFound: vi.fn(),
      onInvalidRequest: vi.fn(),
      onInternalError: vi.fn(),
    },
  };
}

describe("createPolicyChain", () => {
  it("returns a Promise when policies are configured (supports .catch)", async () => {
    const called: string[] = [];
    const policy: Policy = (_ctx, next) => {
      called.push("policy");
      next();
    };
    const out = async (
      _ctx: HttpContext,
      _req: http.IncomingMessage,
      _res: http.ServerResponse,
    ) => {
      called.push("out");
    };

    const chain = createPolicyChain("testDispatch", [policy], out);
    const ctx = createMockContext();
    const result = chain(ctx, ctx.request, ctx.response);

    expect(result).toBeInstanceOf(Promise);
    await result;
    expect(called).toEqual(["policy", "out"]);
  });

  it("awaits async policies and downstream async handler", async () => {
    const order: string[] = [];
    const policy: Policy = async (_ctx, next) => {
      await Promise.resolve();
      order.push("async-policy");
      next();
    };
    const out = async (_ctx: HttpContext) => {
      await Promise.resolve();
      order.push("out");
    };

    const chain = createPolicyChain("asyncDispatch", [policy], out);
    const ctx = createMockContext();
    await chain(ctx);

    expect(order).toEqual(["async-policy", "out"]);
  });

  it("propagates errors from downstream handler to returned Promise", async () => {
    const policy: Policy = (_ctx, next) => {
      next();
    };
    const out = async (_ctx: HttpContext) => {
      throw new Error("handler boom");
    };

    const chain = createPolicyChain("errorDispatch", [policy], out);
    const ctx = createMockContext();

    await expect(chain(ctx)).rejects.toThrow("handler boom");
  });

  it("propagates sync and async errors from policies to returned Promise", async () => {
    const syncThrowPolicy: Policy = () => {
      throw new Error("sync policy boom");
    };
    const asyncThrowPolicy: Policy = async () => {
      throw new Error("async policy boom");
    };
    const out = async (_ctx: HttpContext) => {};

    const syncChain = createPolicyChain("syncErr", [syncThrowPolicy], out);
    const asyncChain = createPolicyChain("asyncErr", [asyncThrowPolicy], out);
    const ctx = createMockContext();

    await expect(syncChain(ctx)).rejects.toThrow("sync policy boom");
    await expect(asyncChain(ctx)).rejects.toThrow("async policy boom");
  });

  it("resolves without calling out when a policy terminates early", async () => {
    const out = vi.fn(async (_ctx: HttpContext) => {});
    const terminatingPolicy: Policy = (ctx) => {
      ctx.response.end();
    };

    const chain = createPolicyChain("earlyExit", [terminatingPolicy], out);
    const ctx = createMockContext();
    await chain(ctx);

    expect(out).not.toHaveBeenCalled();
    expect(ctx.response.end).toHaveBeenCalledOnce();
  });

  it("forwards modified request passed to next() across multiple policies", async () => {
    const modifiedReq = { url: "/modified", headers: {} } as http.IncomingMessage;
    let seenUrl: string | undefined;

    const p1: Policy = (_ctx, next) => {
      next(modifiedReq);
    };
    const p2: Policy = (ctx, next) => {
      seenUrl = ctx.request.url;
      next();
    };
    const out = async (ctx: HttpContext) => {
      expect(ctx.request).toBe(modifiedReq);
    };

    const chain = createPolicyChain("forwardReq", [p1, p2], out);
    const ctx = createMockContext("/original");
    await chain(ctx);

    expect(seenUrl).toBe("/modified");
  });

  it("does not mix params between concurrent invocations", async () => {
    const seen: string[] = [];
    const delayPolicy: Policy = async (_ctx, next) => {
      await new Promise((resolve) => setTimeout(resolve, 10));
      next();
    };
    const out = async (_ctx: HttpContext, tag: string) => {
      seen.push(tag);
    };

    const chain = createPolicyChain("concurrent", [delayPolicy], out);
    await Promise.all([chain(createMockContext(), "first"), chain(createMockContext(), "second")]);

    expect(seen.sort()).toEqual(["first", "second"]);
  });
});

describe("createPolicyChainForRoute", () => {
  it("runs before, method, and after policies in order and returns a Promise", async () => {
    const order: string[] = [];
    const record =
      (label: string): Policy =>
      (_ctx, next) => {
        order.push(label);
        next();
      };
    const out = async (_ctx: HttpContext) => {
      order.push("handler");
    };

    const chain = createPolicyChainForRoute(
      "demoOpDispatch",
      {
        demo: {
          before: [record("before")],
          methodPolicies: {
            op: [record("method")],
          },
          after: [record("after")],
        },
      },
      "demo",
      "op",
      out,
    );

    const result = chain(createMockContext());
    expect(result).toBeInstanceOf(Promise);
    await result;
    expect(order).toEqual(["before", "method", "after", "handler"]);
  });
});
