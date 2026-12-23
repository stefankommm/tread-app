import { Outlet, useNavigate, useRouterState } from "@tanstack/react-router"
import { ShieldAlert } from "lucide-react"

import { EmptyState } from "@/components/ui/empty-state"
import { useHotkeys } from "@/hooks/use-hotkeys"
import { isKey } from "@/lib/hotkeys"
import { useAppState } from "@/lib/live-state"
import { cue } from "@/lib/sound/cues"

import { NAV } from "./nav"
import { Sidebar } from "./sidebar"
import { StatusNotice } from "./status-notice"

/**
 * The main window: the sidebar on the warm ground and the current view in an inset, rounded panel. Keys 1–5 switch
 * views. A view slides in on arrival (220ms), except Trends, whose charts stutter when they mount mid-animation.
 */
export function Shell() {
  const live = useAppState()
  const navigate = useNavigate()
  const pathname = useRouterState({ select: (s) => s.location.pathname })

  useHotkeys((event) => {
    const current = NAV.findIndex((item) => item.to === pathname) + 1
    const view = NAV.findIndex((_, i) => isKey(event, String(i + 1), `Digit${i + 1}`)) + 1
    if (view > 0) {
      event.preventDefault()
      // A held number key switched once; its auto-repeat is not a second "already here".
      if (event.repeat) return
      if (view === current) return cue.bump()
      cue.view(view, current)
      void navigate({ to: NAV[view - 1].to })
    } else if (isKey(event, "t", "KeyT") && pathname !== "/calendar" && pathname !== "/") {
      // T goes to Today from any view. The calendar has its own T: back to this month first, then Today.
      event.preventDefault()
      if (event.repeat) return
      cue.view(1, current)
      void navigate({ to: "/" })
    }
  })

  return (
    <div className="flex h-dvh bg-sidebar text-sidebar-foreground">
      <Sidebar live={live} />
      <main className="relative m-2 ml-0 flex min-w-0 flex-1 flex-col overflow-hidden rounded-xl bg-background text-foreground shadow-xs ring-1 ring-border">
        {live.link === "noAccess" ? (
          <EmptyState
            size="lg"
            className="h-full"
            icon={<ShieldAlert />}
            title="This window has no access to Tread"
            description="Tread answers only the windows it opens itself. Close this one and open Tread from the menu bar or the Dock."
          />
        ) : (
          <div key={pathname} className={pathname === "/trends" ? "flex min-h-0 flex-1 flex-col" : "page-enter flex min-h-0 flex-1 flex-col"}>
            <Outlet />
          </div>
        )}
        <StatusNotice live={live} bluetooth={pathname !== "/"} />
      </main>
    </div>
  )
}
