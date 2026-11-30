import type { MockApiDefinition, MockBody, ResolverConfig } from "@typespec/spec-api";
import { expandDyns, matchValues, ValidationError } from "@typespec/spec-api";
import micromatch from "micromatch";
import { inspect } from "node:util";
import pc from "picocolors";
import { logger } from "../logger.js";
import { loadScenarioMockApis } from "../scenarios-resolver.js";
import { makeServiceCall } from "./helper.js";

const DEFAULT_BASE_URL = "http://localhost:3000";

/** How long to wait for the server under test to accept connections before giving up. */
const SERVER_READY_TIMEOUT_MS = 60_000;
const SERVER_POLL_INTERVAL_MS = 1_000;

export interface ServerTestDiagnostics {
  scenarioName: string;
  message: string;
}

class ServerTestsGenerator {
  private name: string = "";
  private mockApiDefinition: MockApiDefinition;
  private serverBasePath: string = "";
  private resolverConfig: ResolverConfig;

  constructor(name: string, mockApiDefinition: MockApiDefinition, serverBasePath: string) {
    this.name = name;
    this.mockApiDefinition = mockApiDefinition;
    this.serverBasePath = serverBasePath;
    this.resolverConfig = {
      baseUrl: serverBasePath,
    };
  }

  public async executeScenario() {
    log(`Executing ${this.name} endpoint - Method: ${this.mockApiDefinition.method}`);

    const response = await makeServiceCall(
      {
        method: this.mockApiDefinition.method,
        url: `${this.serverBasePath}${this.mockApiDefinition.uri}`,
        uriMode: this.mockApiDefinition.uriMode,
        body: this.mockApiDefinition.request?.body,
        headers: this.mockApiDefinition.request?.headers,
        query: this.mockApiDefinition.request?.query,
        pathParams: this.mockApiDefinition.request?.pathParams,
      },
      this.resolverConfig,
    );

    if (this.mockApiDefinition.response.status !== response.status) {
      throw new ValidationError(
        "Status code mismatch",
        this.mockApiDefinition.response.status,
        response.status,
      );
    }

    if (this.mockApiDefinition.response.body) {
      await this.#validateBody(response, this.mockApiDefinition.response.body);
    }

    if (this.mockApiDefinition.response.headers) {
      const headers = expandDyns(this.mockApiDefinition.response.headers, this.resolverConfig);
      for (const key in headers) {
        if (headers[key] !== response.headers.get(key)) {
          throw new ValidationError(
            `Response headers mismatch`,
            headers[key],
            response.headers.get(key),
          );
        }
      }
    }
  }

  async #validateBody(response: Response, body: MockBody) {
    if (Buffer.isBuffer(body.rawContent)) {
      const responseData = Buffer.from(await response.arrayBuffer());
      const result = matchValues(responseData, body.rawContent);
      if (!result.pass) {
        throw new ValidationError(
          `Raw body mismatch: ${result.message}`,
          body.rawContent,
          responseData,
        );
      }
    } else {
      const responseData = await response.text();
      switch (body.contentType) {
        case "application/xml":
        case "text/plain": {
          const raw =
            typeof body.rawContent === "string"
              ? body.rawContent
              : body.rawContent?.serialize(this.resolverConfig);
          if (raw !== responseData) {
            throw new ValidationError("Response data mismatch", raw, responseData);
          }
          break;
        }
        case "application/json": {
          const expected =
            typeof body.rawContent === "string"
              ? JSON.parse(body.rawContent)
              : body.rawContent?.resolve(this.resolverConfig);
          const actual = JSON.parse(responseData);
          const result = matchValues(actual, expected);
          if (!result.pass) {
            throw new ValidationError(
              `Response data mismatch: ${result.message}`,
              expected,
              actual,
            );
          }
          break;
        }
      }
    }
  }
}

export interface ServerTestOptions {
  baseUrl?: string;
  filter?: string;
}

async function delay(ms: number) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/**
 * Wait for the server under test to accept connections.
 * The base url can point to any server implementing the specs(not only the tsp-spector mock server)
 * so any http response is considered as ready.
 */
async function waitForServer(baseUrl: string) {
  logger.debug(`Executing server tests with base URL: ${baseUrl}`);
  const deadline = Date.now() + SERVER_READY_TIMEOUT_MS;
  let lastError: unknown;
  let retry = 0;

  while (Date.now() < deadline) {
    try {
      await fetch(baseUrl);
      logger.info(`  ${baseUrl} is ready!`);
      return;
    } catch (e) {
      lastError = e;
      retry++;
      logger.info(`Server is not ready yet, retrying...(${retry})`);
      await delay(SERVER_POLL_INTERVAL_MS);
    }
  }

  throw new Error(
    `Server at ${baseUrl} did not become ready within ${SERVER_READY_TIMEOUT_MS / 1000}s: ${lastError}`,
  );
}

export async function serverTest(scenariosPath: string, options: ServerTestOptions = {}) {
  const baseUrl = options.baseUrl ?? DEFAULT_BASE_URL;
  await waitForServer(baseUrl);
  const scenarios = await loadScenarioMockApis(scenariosPath);
  const successfullScenarios: { name: string }[] = [];
  const failureDiagnostics: ServerTestDiagnostics[] = [];

  const allScenarioEntries = Object.entries(scenarios);
  const scenarioEntries = allScenarioEntries.filter(([name]) => {
    const pathlikeName = name.replaceAll("_", "/").toLowerCase();
    const filter = options.filter?.toLowerCase();
    if (filter && !micromatch.isMatch(pathlikeName, filter)) {
      logger.debug(`Skipping scenario: ${pathlikeName}, does not match filter: ${filter}`);
      return false;
    }
    return true;
  });
  // 3. Execute each scenario
  for (const [name, scenario] of scenarioEntries) {
    if (!Array.isArray(scenario.apis)) continue;
    for (const api of scenario.apis) {
      if (api.kind !== "MockApiDefinition") continue;
      const obj: ServerTestsGenerator = new ServerTestsGenerator(name, api, baseUrl);
      try {
        await obj.executeScenario();
        successfullScenarios.push({
          name,
        });
      } catch (e: any) {
        if (e instanceof ValidationError) {
          failureDiagnostics.push({
            scenarioName: name,
            message: [
              `Validation failed: ${e.message}:`,
              ` Expected:\n    ${inspect(e.expected)}`,
              ` Actual:\n    ${inspect(e.actual)}`,
            ].join("\n"),
          });
        } else {
          failureDiagnostics.push({
            scenarioName: name,
            message: `code = ${e.code} \n message = ${e.message} \n name = ${e.name} \n stack = ${e.stack} \n status = ${e.status}`,
          });
        }
      }
    }
  }

  // 4. Print diagnostics
  log("");
  log("Server Tests Diagnostics Summary");

  if (successfullScenarios.length === 0 && failureDiagnostics.length === 0) {
    logger.error("No scenarios were executed");
    return exit(1);
  }

  // Failures are printed first so they don't get lost at the bottom of a large log.
  if (failureDiagnostics.length > 0) {
    log("Failed scenarios");
    failureDiagnostics.forEach((diagnostic) => {
      log(`${pc.red("✘")} Scenario: ${pc.cyan(diagnostic.scenarioName)}`);
      log(`${diagnostic.message}`);
    });
  }

  if (successfullScenarios.length > 0) log("Successfull scenarios");
  successfullScenarios.forEach((diagnostic) => {
    log(`${pc.green("✓")} Scenario: ${pc.cyan(diagnostic.name)}`);
  });

  log(pc.bold(pc.green(`✓ ${successfullScenarios.length} passed`)));
  if (failureDiagnostics.length > 0) {
    log(pc.red(`✘ ${failureDiagnostics.length} failed`));
  }

  return exit(failureDiagnostics.length > 0 ? 1 : 0);
}

/**
 * Exit with the given code without losing any buffered output.
 * `process.exit()` discards pending writes when stdout is a pipe(e.g. in CI) which would
 * otherwise truncate the diagnostics printed above.
 */
function exit(code: number) {
  process.exitCode = code;
  process.stdout.write("", () => process.exit(code));
}

function log(message: string) {
  // eslint-disable-next-line no-console
  console.log(message);
}
