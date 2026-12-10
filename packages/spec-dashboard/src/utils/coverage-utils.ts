import type { ScenarioData, ScenarioStatus } from "@typespec/spec-coverage-sdk";
import type { GeneratorCoverageSuiteReport } from "../apis.js";

export function isScenarioCompleted(status: ScenarioStatus | undefined): boolean {
  return status === "pass" || status === "not-applicable" || status === "not-supported";
}

/**
 * Calculates the ratio of completed (pass, not-applicable, not-supported) scenarios.
 * @param scenarios - All scenarios to consider
 * @param report - The generator coverage report
 * @param scope - Optional underscore-separated group name to filter scenarios by
 * @returns A ratio between 0 and 1
 */
export function getCompletedRatio(
  scenarios: ScenarioData[],
  report: GeneratorCoverageSuiteReport,
  scope: string = "",
): number {
  const filtered = scope ? scenarios.filter((x) => x.name.startsWith(`${scope}_`)) : scenarios;
  let coveredCount = 0;
  for (const scenario of filtered) {
    const status = report.results[scenario.name];
    if (isScenarioCompleted(status)) {
      coveredCount++;
    }
  }

  return filtered.length > 0 ? coveredCount / filtered.length : 0;
}
