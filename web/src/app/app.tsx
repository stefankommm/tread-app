import { RouterProvider } from "@tanstack/react-router"

import { StateSounds } from "@/lib/sound/sound-cues"

import { Providers } from "./providers"
import { router } from "./router"

/** The main window. */
export function App() {
  return (
    <Providers>
      {/* Only here: the popover never voices the treadmill's state, so nothing sounds twice. */}
      <StateSounds />
      <RouterProvider router={router} />
    </Providers>
  )
}
