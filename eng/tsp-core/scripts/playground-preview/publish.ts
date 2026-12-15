// Publishes the playground preview HTML built by build.ts as the PR's "Playground preview" artifact.
// PR artifacts are in public preview, so failures are reported as pipeline warnings instead of
// failing the Try It job.
//
// Usage: node publish.ts <preview.html> <pr-head-commit>
import { readFile } from "node:fs/promises";

const ARTIFACT_NAME = "Playground preview";

try {
  await main();
} catch (e) {
  console.log(`##vso[task.logissue type=warning]Failed to publish ${ARTIFACT_NAME} artifact: ${e}`);
}

async function main() {
  const [file, commit] = process.argv.slice(2);
  const repo = process.env["BUILD_REPOSITORY_ID"];
  const prNumber = process.env["SYSTEM_PULLREQUEST_PULLREQUESTNUMBER"];
  const ghToken = process.env.GH_TOKEN;
  if (file === undefined || commit === undefined) {
    throw new Error("Usage: node publish.ts <preview.html> <pr-head-commit>");
  }
  if (repo === undefined || prNumber === undefined) {
    throw new Error("BUILD_REPOSITORY_ID and SYSTEM_PULLREQUEST_PULLREQUESTNUMBER must be set");
  }
  if (ghToken === undefined) {
    throw new Error("GH_TOKEN environment variable is not set");
  }

  const url = `https://api.github.com/repos/${repo}/pulls/${prNumber}/artifacts/${encodeURIComponent(ARTIFACT_NAME)}`;
  const response = await fetch(url, {
    method: "PUT",
    headers: {
      "User-Agent": "nodejs",
      "Content-Type": "application/json",
      Authorization: `Bearer ${ghToken}`,
    },
    body: JSON.stringify({
      type: "embedded_html",
      commit_oid: commit,
      body: await readFile(file, "utf-8"),
    }),
  });
  if (!response.ok) {
    throw new Error(`${response.status} ${response.statusText}\n${await response.text()}`);
  }
  console.log(`Published "${ARTIFACT_NAME}" artifact for ${repo}#${prNumber} at ${commit}.`);
}
