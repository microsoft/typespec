import { getProgram } from "#test/utils.js";
import type { Model } from "@typespec/compiler";
import { expect, it } from "vitest";
import { InterfaceDeclaration } from "../../../src/typescript/components/interface-declaration.js";
import { TestFile } from "../utils.jsx";

it("emits ArrayBuffer-backed typed arrays for bytes and derived scalars", async () => {
  const program = await getProgram(`
    scalar PayloadBytes extends bytes;

    model Payload {
      raw: bytes;
      derived: PayloadBytes;
    }
  `);
  const [payload] = program.resolveTypeReference("Payload");

  expect(
    <TestFile program={program}>
      <InterfaceDeclaration export type={payload as Model} />
    </TestFile>,
  ).toRenderTo(`
    export interface Payload {
      raw: Uint8Array<ArrayBuffer>;
      derived: Uint8Array<ArrayBuffer>;
    }
  `);
});
