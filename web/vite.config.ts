import path from "path"
import tailwindcss from "@tailwindcss/vite"
import react from "@vitejs/plugin-react"
import { defineConfig } from "vite"

// The page is embedded into the app from src/Tread.App/wwwroot. The server has no SPA fallback, so routing is by
// hash only. `pnpm dev:mock` (mode "mock", .env.mock) runs against the in-browser mock instead of the app.
export default defineConfig({
  build: { sourcemap: false, outDir: "../src/Tread.App/wwwroot", emptyOutDir: true },
  plugins: [react({ babel: { plugins: [["babel-plugin-react-compiler"]] } }), tailwindcss()],
  // changeOrigin stays off: the app refuses a request whose Origin is not its own Host, and the browser's Origin here
  // is this server's (the string shorthand would rewrite Host to 5740 and every POST would get a 403).
  server: {
    host: "127.0.0.1",
    port: 5741,
    strictPort: true,
    proxy: { "/api": { target: "http://127.0.0.1:5740", changeOrigin: false } },
  },
  resolve: { alias: { "@": path.resolve(__dirname, "./src") } },
})
