/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** "1" under `pnpm dev:mock`: the API is answered in the browser by src/mock. */
  readonly VITE_MOCK?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}

interface External {
  /** Photino's bridge to the native side. Absent in a plain browser. */
  sendMessage?: (message: string) => void
}
