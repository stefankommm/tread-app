// The segmented track: ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import * as React from "react"
import { type VariantProps } from "class-variance-authority"
import { Toggle as TogglePrimitive } from "@base-ui/react/toggle"
import { ToggleGroup as ToggleGroupPrimitive } from "@base-ui/react/toggle-group"

import { cn } from "@/lib/utils"
import { toggleVariants } from "@/components/ui/toggle"

/**
 * A group of toggles (Base UI ToggleGroup: one Tab stop, ← → move between
 * the items). Single choice by default; `multiple` for several.
 *
 * variant="segmented" is the segmented control (Siteplane's tabs track): a
 * recessed track (h-8, 40px items on touch) and one raised pill under the
 * pressed item that slides to the new one in 250ms. The pill is drawn by the
 * group, measured from the pressed item, so the items have no fill of their
 * own. Controlled single choice that can't be emptied:
 *
 *   <ToggleGroup variant="segmented" aria-label={t`View`} value={[view]}
 *     onValueChange={([v]) => v && setView(v)}>
 *     <ToggleGroupItem value="program">Program</ToggleGroupItem>…
 *   </ToggleGroup>
 *
 * Phones: `className="max-sm:w-full max-sm:*:flex-1"` makes the track span
 * its row with the items sharing it (the pill follows).
 */
const ToggleGroupContext = React.createContext<
  VariantProps<typeof toggleVariants> & {
    spacing?: number
    orientation?: "horizontal" | "vertical"
  }
>({
  size: "default",
  variant: "default",
  spacing: 0,
  orientation: "horizontal",
})

function ToggleGroup({
  className,
  variant,
  size,
  // Segmented items sit 2px apart inside the track, not fused edges.
  spacing = variant === "segmented" ? 0.5 : 0,
  orientation = "horizontal",
  children,
  ...props
}: ToggleGroupPrimitive.Props &
  VariantProps<typeof toggleVariants> & {
    spacing?: number
    orientation?: "horizontal" | "vertical"
  }) {
  const segmented = variant === "segmented"
  const groupRef = React.useRef<HTMLDivElement>(null)
  const pillRef = React.useRef<HTMLSpanElement>(null)
  useSlidingPill(segmented, groupRef, pillRef)
  return (
    <ToggleGroupPrimitive
      ref={groupRef}
      data-slot="toggle-group"
      data-variant={variant}
      data-size={size}
      data-spacing={spacing}
      data-orientation={orientation}
      style={{ "--gap": spacing } as React.CSSProperties}
      className={cn(
        "group/toggle-group flex w-fit max-w-full flex-row items-center gap-[--spacing(var(--gap))] rounded-md data-vertical:flex-col data-vertical:items-stretch",
        // The track: a faint recessed fill with an inner hairline, no border.
        // On touch the items set the height (40px, a tap target).
        segmented
          ? "relative isolate h-8 rounded-[10px] bg-(--track-fill) p-0.5 shadow-track pointer-coarse:h-auto"
          : "data-[size=sm]:rounded-[min(var(--radius-md),8px)]",
        className
      )}
      {...props}
    >
      {segmented && (
        <span
          ref={pillRef}
          aria-hidden
          hidden
          data-slot="toggle-group-pill"
          className="pointer-events-none absolute inset-y-0.5 left-(--seg-left) w-(--seg-width) rounded-md bg-background shadow-selection transition-[left,width] duration-250 ease-panel motion-reduce:transition-none dark:bg-foreground/12"
        />
      )}
      <ToggleGroupContext.Provider
        value={{ variant, size, spacing, orientation }}
      >
        {children}
      </ToggleGroupContext.Provider>
    </ToggleGroupPrimitive>
  )
}

/*
 * Puts the pill under the pressed item: its offsetLeft and offsetWidth in
 * the track. Measured again when the pressed item changes (a mutation
 * observer, as Base UI keeps the pressed state itself when uncontrolled)
 * and when the track or an item is resized. Hidden while nothing is pressed.
 */
function useSlidingPill(enabled: boolean, groupRef: React.RefObject<HTMLDivElement | null>, pillRef: React.RefObject<HTMLSpanElement | null>) {
  React.useLayoutEffect(() => {
    const group = groupRef.current
    const pill = pillRef.current
    if (!enabled || !group || !pill) return
    const place = () => {
      const item = group.querySelector<HTMLElement>("[data-slot=toggle-group-item][data-pressed]")
      pill.hidden = !item || item.offsetWidth === 0
      if (!item) return
      pill.style.setProperty("--seg-left", `${item.offsetLeft}px`)
      pill.style.setProperty("--seg-width", `${item.offsetWidth}px`)
    }
    place()
    // No ResizeObserver (jsdom): placed now, and still following the pressed item.
    const resize = typeof ResizeObserver === "function" ? new ResizeObserver(place) : null
    resize?.observe(group)
    for (const item of group.querySelectorAll("[data-slot=toggle-group-item]")) resize?.observe(item)
    const pressed = new MutationObserver(place)
    pressed.observe(group, { attributes: true, attributeFilter: ["data-pressed"], subtree: true })
    return () => {
      resize?.disconnect()
      pressed.disconnect()
    }
  }, [enabled, groupRef, pillRef])
}

function ToggleGroupItem({
  className,
  children,
  variant = "default",
  size = "default",
  ...props
}: TogglePrimitive.Props &
  VariantProps<typeof toggleVariants>) {
  const context = React.useContext(ToggleGroupContext)

  return (
    <TogglePrimitive
      data-slot="toggle-group-item"
      data-variant={context.variant || variant}
      data-size={context.size || size}
      data-spacing={context.spacing}
      className={cn(
        "shrink-0 group-data-[spacing=0]/toggle-group:rounded-none group-data-[spacing=0]/toggle-group:px-2 focus:z-10 focus-visible:z-10 group-data-horizontal/toggle-group:data-[spacing=0]:first:rounded-l-md group-data-vertical/toggle-group:data-[spacing=0]:first:rounded-t-md group-data-horizontal/toggle-group:data-[spacing=0]:last:rounded-r-md group-data-vertical/toggle-group:data-[spacing=0]:last:rounded-b-md group-data-horizontal/toggle-group:data-[spacing=0]:data-[variant=outline]:border-l-0 group-data-vertical/toggle-group:data-[spacing=0]:data-[variant=outline]:border-t-0 group-data-horizontal/toggle-group:data-[spacing=0]:data-[variant=outline]:first:border-l group-data-vertical/toggle-group:data-[spacing=0]:data-[variant=outline]:first:border-t",
        toggleVariants({
          variant: context.variant || variant,
          size: context.size || size,
        }),
        // Segmented items: above the group's sliding pill (z-10), the track's
        // inner height, inset focus (the track crowds an outside ring).
        (context.variant || variant) === "segmented" &&
          "relative z-10 h-7 rounded-md px-3 text-body font-medium focus-ring-inset pointer-coarse:h-10",
        className
      )}
      {...props}
    >
      {children}
    </TogglePrimitive>
  )
}

export { ToggleGroup, ToggleGroupItem }
