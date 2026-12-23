import { Link, useRouterState, type LinkProps } from "@tanstack/react-router"
import { Footprints } from "lucide-react"
import type { ReactNode } from "react"

import { Kbd } from "@/components/ui/kbd"
import { ConnectionBadge } from "@/components/walk/connection-badge"
import { useUnits } from "@/hooks/use-settings"
import { isDesktopShell } from "@/lib/desktop"
import { formatSteps } from "@/lib/format"
import { cue } from "@/lib/sound/cues"
import type { LiveState } from "@/lib/live-state"
import { cn } from "@/lib/utils"

import { NAV } from "./nav"

/**
 * The fixed 13rem sidebar on the warm --sidebar ground: the views in two groups, and at the bottom the connection
 * row (what the treadmill is doing; it opens Devices). In the desktop shell its top strip is empty room for the
 * traffic lights and a drag region; in a browser the strip is a small wordmark.
 */
export function Sidebar({ live }: { live: LiveState }) {
  const units = useUnits()
  const steps = live.app?.today.steps
  return (
    <nav aria-label="Views" className="flex w-52 shrink-0 flex-col px-2 pb-2 select-none">
      <div data-drag-region className={cn("flex shrink-0 items-center px-1.75", isDesktopShell ? "h-(--traffic-gap)" : "h-14")}>
        {!isDesktopShell && (
          <span className="flex items-center gap-2 text-title">
            <span className="flex size-6 items-center justify-center rounded-md bg-gradient-to-b from-orange-400 to-orange-500 text-white shadow-xs">
              <Footprints className="size-3.5" strokeWidth={2.25} />
            </span>
            Tread
          </span>
        )}
      </div>
      <div className="flex flex-col gap-0.5">
        {NAV.slice(0, 3).map((item, i) => (
          <NavItem key={item.to} to={item.to} icon={<item.icon />} hotkey={i + 1} trailing={item.to === "/" && steps !== undefined ? formatSteps(steps) : undefined}>
            {item.label}
          </NavItem>
        ))}
      </div>
      <div className="mt-5 flex flex-col gap-0.5">
        {NAV.slice(3).map((item, i) => (
          <NavItem key={item.to} to={item.to} icon={<item.icon />} hotkey={i + 4}>
            {item.label}
          </NavItem>
        ))}
      </div>
      <Link
        to="/devices"
        className="mt-auto flex h-12 items-center rounded-lg px-2 outline-none focus-ring-inset hover:bg-sidebar-accent"
        aria-label="Treadmill connection, open Devices"
      >
        <ConnectionBadge live={live} units={units} layout="stacked" />
      </Link>
    </nav>
  )
}

function NavItem({ to, icon, hotkey, trailing, children }: { to: LinkProps["to"]; icon: ReactNode; hotkey: number; trailing?: string; children: ReactNode }) {
  const pathname = useRouterState({ select: (s) => s.location.pathname })
  const current = NAV.findIndex((item) => item.to === pathname) + 1
  return (
    <Link
      to={to}
      // The same note as the key; the view already shown says nothing.
      onClick={() => current !== hotkey && cue.view(hotkey, current)}
      activeOptions={{ exact: to === "/", includeSearch: false }}
      className="group/nav flex h-8 items-center gap-2 rounded-md px-1.75 text-body text-sidebar-foreground outline-none focus-ring-inset hover:bg-sidebar-accent data-[status=active]:bg-sidebar-accent data-[status=active]:font-medium [&>svg]:size-4.5 [&>svg]:shrink-0 [&>svg]:text-muted-foreground data-[status=active]:[&>svg]:text-foreground"
    >
      {icon}
      <span className="min-w-0 flex-1 truncate">{children}</span>
      {trailing && <span className="text-ui font-normal text-muted-foreground tabular-nums group-hover/nav:hidden">{trailing}</span>}
      <Kbd size="sm" className={cn("hidden bg-transparent group-hover/nav:inline-flex", !trailing && "group-focus-visible/nav:inline-flex")}>
        {hotkey}
      </Kbd>
    </Link>
  )
}
