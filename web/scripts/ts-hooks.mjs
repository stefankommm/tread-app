// Lets plain Node (22.18+, which strips TypeScript types itself) import the page's modules as Vite resolves them:
// "@/…" from src/, extensionless relative imports as .ts or .tsx, and JSON as a default export. Used by the sound
// checks and tests:  node --import ./scripts/ts-hooks.mjs <script>
import { existsSync } from "node:fs"
import { readFile } from "node:fs/promises"
import { register } from "node:module"
import { fileURLToPath, pathToFileURL } from "node:url"

if (!import.meta.url.includes("?hooks")) {
  register(`${import.meta.url}?hooks`, import.meta.url)
}

const src = new URL("../src/", import.meta.url)

export async function resolve(specifier, context, next) {
  const base = specifier.startsWith("@/") ? new URL(specifier.slice(2), src) : specifier.startsWith(".") && context.parentURL ? new URL(specifier, context.parentURL) : null
  if (base && !/\.[cm]?[jt]sx?$|\.json$/.test(base.pathname)) {
    for (const ext of [".ts", ".tsx", "/index.ts"]) {
      const path = fileURLToPath(base) + ext
      if (existsSync(path)) return { url: pathToFileURL(path).href, shortCircuit: true }
    }
  }
  if (base) return next(base.href, context)
  return next(specifier, context)
}

export async function load(url, context, next) {
  if (url.endsWith(".json")) {
    return { format: "module", source: `export default ${await readFile(fileURLToPath(url), "utf8")}`, shortCircuit: true }
  }
  return next(url, context)
}
