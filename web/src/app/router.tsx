import { createBrowserHistory, createRootRoute, createRoute, createRouter } from "@tanstack/react-router"

import { Shell } from "@/app/shell"
import { validateCalendarSearch } from "@/app/search"
import { CalendarView } from "@/views/calendar"
import { DevicesView } from "@/views/devices"
import { SettingsView } from "@/views/settings"
import { TodayView } from "@/views/today"
import { TrendsView } from "@/views/trends"

/*
 * Code-defined routes on hash history: the app serves the page from embedded files with no SPA fallback, so every
 * address must be "/" plus a #/fragment. Search parameters live after the fragment's path (#/calendar?month=…).
 * Read them in a view with `useSearch({ from: "/calendar" })`; move with `useNavigate()` or <Link to="/calendar">.
 */
/*
 * TanStack's createHashHistory reads the route as hash path + the page's own query + hash query. The page always
 * has a query of its own (?shell=desktop, ?view=mini, ?mock=…), so "#/calendar?month=2026-10" was read as
 * month "2026-10?shell=desktop", failed validation and was dropped. This one reads the route from the fragment
 * alone and leaves the page's query where it is.
 */
function fragmentHistory() {
  return createBrowserHistory({
    parseLocation: () => {
      const href = window.location.hash.slice(1) || "/"
      const q = href.indexOf("?")
      const key = Math.random().toString(36).slice(2, 8)
      return {
        href,
        pathname: q < 0 ? href : href.slice(0, q),
        search: q < 0 ? "" : href.slice(q),
        hash: "",
        state: window.history.state ?? { __TSR_index: 0, key, __TSR_key: key },
      }
    },
    createHref: (href) => `${window.location.pathname}${window.location.search}#${href}`,
  })
}

const root = createRootRoute({ component: Shell })

const today = createRoute({ getParentRoute: () => root, path: "/", component: TodayView })
const calendar = createRoute({ getParentRoute: () => root, path: "/calendar", component: CalendarView, validateSearch: validateCalendarSearch })
const trends = createRoute({ getParentRoute: () => root, path: "/trends", component: TrendsView })
const devices = createRoute({ getParentRoute: () => root, path: "/devices", component: DevicesView })
const settings = createRoute({ getParentRoute: () => root, path: "/settings", component: SettingsView })

export const router = createRouter({
  routeTree: root.addChildren([today, calendar, trends, devices, settings]),
  history: fragmentHistory(),
  defaultPreload: "intent",
})

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router
  }
}
