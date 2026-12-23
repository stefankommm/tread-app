// The pill track and the line: ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { createContext, useContext } from "react"
import { Tabs as TabsPrimitive } from "@base-ui/react/tabs"
import { cn } from "@/lib/utils"

/**
 * Tabs (Base UI: ← → between tabs, an indicator that slides to the active
 * one using Base UI's own --active-tab-* vars). TabsList `variant`:
 *
 *   pill  (default) the segmented track: a recessed fill with an inner
 *         hairline, and a raised pill under the active tab, as
 *         ToggleGroup variant="segmented". For switching views of one thing.
 *   line  no track: the tabs on a hairline, the active one underlined in the
 *         foreground colour (Settings, a record's sections).
 *
 *   <Tabs value={tab} onValueChange={setTab}>
 *     <TabsList variant="line"><TabsTab value="general">…</TabsTab>…</TabsList>
 *     <TabsPanel value="general">…</TabsPanel>
 *   </Tabs>
 *
 * Below sm the row never wraps (a tab alone on a second row read as a
 * separate control, and the indicator jumped rows): it scrolls sideways
 * instead and fades at an edge with more tabs behind it (scroll-fade-x).
 * Focus is drawn inside the tab, so the scrolling row can't clip it.
 */
type TabsVariant = "pill" | "line"
const TabsVariantContext = createContext<TabsVariant>("pill")

function Tabs({ className, ...props }: TabsPrimitive.Root.Props) {
  return <TabsPrimitive.Root data-slot="tabs" className={cn("flex min-h-0 flex-col gap-4", className)} {...props} />
}

const LIST: Record<TabsVariant, string> = {
  pill: "w-fit max-w-full gap-0.5 rounded-[10px] bg-(--track-fill) p-0.5 shadow-track",
  line: "gap-3 p-0 shadow-[inset_0_-1px_0_var(--color-border)]",
}

const INDICATOR: Record<TabsVariant, string> = {
  pill: "rounded-md bg-background shadow-selection dark:bg-foreground/12",
  line: "top-auto bottom-0 h-0.5 rounded-none bg-foreground",
}

const TAB: Record<TabsVariant, string> = {
  pill: "h-7 rounded-md px-3 pointer-coarse:h-10",
  line: "rounded-none px-1 pt-1.5 pb-2.5",
}

function TabsList({ className, children, variant = "pill", ...props }: TabsPrimitive.List.Props & { variant?: TabsVariant }) {
  return (
    <TabsPrimitive.List
      data-slot="tabs-list"
      data-variant={variant}
      className={cn(
        "relative flex flex-wrap items-center max-sm:flex-nowrap max-sm:overflow-x-auto max-sm:scroll-fade-x max-sm:[scrollbar-width:none]",
        LIST[variant],
        className,
      )}
      {...props}
    >
      {/* Slides to the active tab using Base UI's own --active-tab-* vars;
          sits behind the tabs (DOM order, and they are z-10). */}
      <TabsPrimitive.Indicator
        data-slot="tabs-indicator"
        className={cn(
          "absolute top-(--active-tab-top) left-(--active-tab-left) h-(--active-tab-height) w-(--active-tab-width) transition-all duration-250 ease-panel motion-reduce:transition-none",
          INDICATOR[variant],
        )}
      />
      <TabsVariantContext.Provider value={variant}>{children}</TabsVariantContext.Provider>
    </TabsPrimitive.List>
  )
}

function TabsTab({ className, ...props }: TabsPrimitive.Tab.Props) {
  const variant = useContext(TabsVariantContext)
  return (
    <TabsPrimitive.Tab
      data-slot="tabs-trigger"
      className={cn(
        "relative z-10 shrink-0 text-body font-medium whitespace-nowrap text-muted-foreground transition-colors outline-none hover:text-foreground focus-ring-inset data-[active]:text-foreground",
        TAB[variant],
        className
      )}
      {...props}
    />
  )
}

/**
 * A panel. An inactive one is unmounted unless it has `keepMounted`, which a
 * panel holding a form needs, or switching tabs drops what was typed
 * (VEN-01). Kept mounted, an inactive panel is `hidden` (Tailwind's preflight
 * makes that beat `flex`) and `inert`: no layout, no focus.
 */
function TabsPanel({ className, ...props }: TabsPrimitive.Panel.Props) {
  return <TabsPrimitive.Panel data-slot="tabs-content" className={cn("flex min-h-0 flex-col gap-6 outline-none", className)} {...props} />
}

export { Tabs, TabsList, TabsTab, TabsPanel }
