// Writes THIRD-PARTY.md: every package of package-lock.json with the licence its package.json declares (npm run licenses).
import fs from "node:fs";
import path from "node:path";

const lock = JSON.parse(fs.readFileSync("package-lock.json", "utf8"));
const direct = JSON.parse(fs.readFileSync("package.json", "utf8"));
const rows = [];
for (const [p, info] of Object.entries(lock.packages)) {
  if (!p) continue;
  let licence = info.license;
  if (!licence) {
    try {
      licence = JSON.parse(fs.readFileSync(path.join(p, "package.json"), "utf8")).license;
    } catch {
      licence = undefined;
    }
  }
  rows.push({ name: p.replace(/^.*node_modules\//, ""), version: info.version, licence: licence || "see package", dev: Boolean(info.dev) });
}
rows.sort((a, b) => a.name.localeCompare(b.name));
let out = "# Third-party software of the public site (site/)\n\n";
out += "Every package of `site/package-lock.json`, with its licence as its `package.json` declares it. *Shipped* packages end up in the built site (the dependencies and what they depend on); *build* packages are used only to build and test it. `npm run licenses` regenerates this file.\n\n";
out += `Direct dependencies: ${Object.keys(direct.dependencies).map((n) => `\`${n}\``).join(", ")}. Direct build dependencies: ${Object.keys(direct.devDependencies).map((n) => `\`${n}\``).join(", ")}.\n\n`;
out += "The shared Conduit stylesheet (`public/styles.css`) and the default avatar (`public/default-avatar.svg`) come from the RealWorld project and are MIT-licensed: see `NOTICE` at the root of the repository. `public/icons.css` and the rest of `src/` are this application's own.\n\n";
for (const [title, dev] of [["Shipped", false], ["Build and test only", true]]) {
  out += `## ${title}\n\n| Package | Version | Licence |\n|---|---|---|\n`;
  for (const r of rows.filter((x) => x.dev === dev)) out += `| ${r.name} | ${r.version} | ${r.licence} |\n`;
  out += "\n";
}
fs.writeFileSync("THIRD-PARTY.md", out);
