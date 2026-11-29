// Backfills Linux native packages that transitive dependencies require when the
// lockfile was authored on a different platform. npm does not self-heal
// platform-specific optional dependencies in that case (see the
// ERR_SWC_NATIVE_CACHE / lightningcss incidents).
//
// The lockfile now records every platform variant, so `npm ci` on Linux installs
// them and this script becomes a no-op. It is kept as a safety net for lockfiles
// regenerated on Windows and is always a no-op on non-Linux platforms.
import { execFileSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";

if (process.platform !== "linux") {
  console.log(`[ci-install-platform-deps] skipped on ${process.platform}`);
  process.exit(0);
}

const pairs = [
  ["@parcel/watcher", "@parcel/watcher-linux-x64-glibc"],
  ["lightningcss", "lightningcss-linux-x64-gnu"],
  ["@tailwindcss/oxide", "@tailwindcss/oxide-linux-x64-gnu"],
  ["typescript", "@typescript/typescript-linux-x64"],
  ["@img/sharp", "@img/sharp-linux-x64"]
];

let lock;
try {
  lock = JSON.parse(readFileSync("package-lock.json", "utf8"));
} catch (error) {
  console.warn(`[ci-install-platform-deps] could not read package-lock.json: ${error.message}`);
  process.exit(0);
}

const missing = [];
for (const [base, linuxPackage] of pairs) {
  // Already installed (npm ci resolved the optional dependency for this platform).
  if (existsSync(`node_modules/${linuxPackage}/package.json`)) {
    continue;
  }

  const version = lock.packages?.[`node_modules/${base}`]?.version;
  if (version) {
    missing.push(`${linuxPackage}@${version}`);
  }
}

if (missing.length === 0) {
  console.log("[ci-install-platform-deps] all Linux native packages already present");
  process.exit(0);
}

const run = (specs) =>
  execFileSync("npm", ["install", "--no-save", "--no-audit", "--no-fund", ...specs], {
    stdio: "inherit"
  });

console.log(`[ci-install-platform-deps] installing: ${missing.join(" ")}`);
try {
  run(missing);
} catch {
  // Fall back to unpinned versions if a locked version is not published for Linux.
  const unpinned = pairs
    .map(([, linuxPackage]) => linuxPackage)
    .filter((linuxPackage) => !existsSync(`node_modules/${linuxPackage}/package.json`));
  console.log(`[ci-install-platform-deps] retrying unpinned: ${unpinned.join(" ")}`);
  run(unpinned);
}
