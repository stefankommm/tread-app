import { Bluetooth, CalendarDays, Footprints, Settings2, TrendingUp } from "lucide-react"

/** The views in sidebar order; the keys 1–5 follow it (shell.tsx). */
export const NAV = [
  { to: "/", label: "Today", icon: Footprints },
  { to: "/calendar", label: "Calendar", icon: CalendarDays },
  { to: "/trends", label: "Trends", icon: TrendingUp },
  { to: "/devices", label: "Devices", icon: Bluetooth },
  { to: "/settings", label: "Settings", icon: Settings2 },
] as const
