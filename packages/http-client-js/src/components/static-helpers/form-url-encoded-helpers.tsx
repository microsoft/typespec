import { code, refkey } from "@alloy-js/core";
import * as ts from "@alloy-js/typescript";

export function getEncodeFormUrlEncodedReference() {
  return refkey("encodeFormUrlEncoded", "function", "static-helpers");
}

export function FormUrlEncodedHelpers() {
  return (
    <ts.SourceFile path="form-url-encoded-helpers.ts">
      <ts.FunctionDeclaration
        name="encodeFormUrlEncoded"
        parameters={[{ name: "body", type: "unknown", refkey: refkey() }]}
        export
        returnType="string | undefined"
        refkey={getEncodeFormUrlEncodedReference()}
      >
        {code`
        if (body === undefined || body === null) {
          return undefined;
        }
        if (typeof body === "string") {
          return body;
        }

        const params = new URLSearchParams();
        for (const [key, value] of Object.entries(JSON.parse(JSON.stringify(body)))) {
          for (const item of Array.isArray(value) ? value : [value]) {
            if (item !== null) {
              params.append(key, typeof item === "object" ? JSON.stringify(item) : String(item));
            }
          }
        }
        return params.toString();
        `}
      </ts.FunctionDeclaration>
    </ts.SourceFile>
  );
}
