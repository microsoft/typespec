import type { ScenarioData } from "@typespec/spec-coverage-sdk";
import { describe, expect, it } from "vitest";
import type { GeneratorCoverageSuiteReport } from "../apis.js";
import { getCompletedRatio } from "./coverage-utils.js";

const scenarios: ScenarioData[] = [
  "Azure_OperationTemplates_Lro_create",
  "Azure_OperationTemplates_Lro_Nested_delete",
  "Azure_OperationTemplates_LroPaging_create",
].map((name) => ({
  name,
  scenarioDoc: "",
  location: {
    path: "test.tsp",
    start: { line: 1, character: 1 },
    end: { line: 2, character: 1 },
  },
}));

const report: GeneratorCoverageSuiteReport = {
  generatorMetadata: { name: "test", version: "1.0.0", mode: "standard" },
  scenariosMetadata: { packageName: "test", version: "1.0.0", commit: "abc123" },
  createdAt: "2026-01-01T00:00:00Z",
  results: {
    Azure_OperationTemplates_Lro_create: "pass",
    Azure_OperationTemplates_Lro_Nested_delete: "not-applicable",
    Azure_OperationTemplates_LroPaging_create: "fail",
  },
};

describe("getCompletedRatio", () => {
  it("counts direct and nested group scenarios without including similarly named siblings", () => {
    expect(getCompletedRatio(scenarios, report, "Azure_OperationTemplates_Lro")).toBe(1);
    expect(getCompletedRatio(scenarios, report, "Azure_OperationTemplates_LroPaging")).toBe(0);
  });

  it("counts all scenarios when no scope is provided", () => {
    expect(getCompletedRatio(scenarios, report)).toBe(2 / 3);
  });

  it("returns zero when no scenarios belong to the group", () => {
    expect(getCompletedRatio(scenarios, report, "Azure_OperationTemplates_Missing")).toBe(0);
  });
});
