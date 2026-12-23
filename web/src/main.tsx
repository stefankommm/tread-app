import { StrictMode } from "react"
import { createRoot } from "react-dom/client"

import "./index.css"
// First, before anything reads the address: takes #access=<token> out of it, so the hash router starts clean.
import "@/lib/api"
import { installDesktopShell, isDesktopShell, isMiniView, isNativeShell } from "@/lib/desktop"
import { consumeUnhandledKeys } from "@/lib/sound/quiet-keys"
import { installSound } from "@/lib/sound/sound"

async function boot() {
  // The mock is a dynamic import behind the flag, so a production build leaves it out entirely.
  if (import.meta.env.VITE_MOCK === "1") (await import("./mock")).installMock()
  if (isDesktopShell) installDesktopShell()
  consumeUnhandledKeys()
  installSound({ shell: isNativeShell })
  const root = createRoot(document.getElementById("root")!)
  // Two pages in one bundle: the menu bar popover (/?view=mini) and the main window. The popover never loads the
  // router, so its address stays as the app opened it.
  if (isMiniView) {
    const { MiniApp } = await import("@/views/mini")
    root.render(
      <StrictMode>
        <MiniApp />
      </StrictMode>,
    )
  } else {
    const { App } = await import("@/app/app")
    root.render(
      <StrictMode>
        <App />
      </StrictMode>,
    )
  }
}

void boot()
