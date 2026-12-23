// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { ScrollArea as ScrollAreaPrimitive } from "@base-ui/react/scroll-area"

import { cn } from "@/lib/utils"

/**
 * A scrolling region (Base UI ScrollArea): native scrolling with the
 * browser's bar hidden, a thin overlay bar that shows while hovered or
 * scrolled, and a 16px fade at an edge only while there is more beyond it.
 *
 *   <ScrollArea className="max-h-80" viewportClassName="px-4">…</ScrollArea>
 *
 * The root is a flex column and the viewport its `flex-1 min-h-0` child, so
 * the area shrinks to whatever its parent gives it: a `flex-1` child of a
 * flex column with a max height (DialogBody), or its own `h-*` / `max-h-*`.
 * The root carries Base UI's `data-overflow-y-start` / `data-overflow-y-end`
 * (more above / below), which siblings can read: DialogShell's footer shows
 * its rule only while the body has more below. `className` goes on the root,
 * `viewportClassName` on the element that scrolls.
 */
export function ScrollArea({
  className,
  viewportClassName,
  children,
  ...props
}: ScrollAreaPrimitive.Root.Props & { className?: string; viewportClassName?: string }) {
  return (
    <ScrollAreaPrimitive.Root data-slot="scroll-area" className={cn("relative flex min-h-0 flex-col overflow-hidden", className)} {...props}>
      <ScrollAreaPrimitive.Viewport
        data-slot="scroll-area-viewport"
        className={cn(
          "min-h-0 flex-1 overscroll-contain outline-none focus-ring-inset",
          // The fade grows with the distance to the edge, up to 1rem, so it
          // is gone at the very top and bottom (Base UI's overflow vars).
          "[--fade:1rem] mask-t-from-[calc(100%-min(var(--fade),var(--scroll-area-overflow-y-start)))] mask-b-from-[calc(100%-min(var(--fade),var(--scroll-area-overflow-y-end)))]",
          viewportClassName,
        )}
      >
        {/* min-width 0: the content wraps to the viewport instead of widening it. */}
        <ScrollAreaPrimitive.Content data-slot="scroll-area-content" style={{ minWidth: 0 }}>
          {children}
        </ScrollAreaPrimitive.Content>
      </ScrollAreaPrimitive.Viewport>
      <ScrollBar orientation="vertical" />
      <ScrollBar orientation="horizontal" />
    </ScrollAreaPrimitive.Root>
  )
}

function ScrollBar({ orientation }: { orientation: "vertical" | "horizontal" }) {
  return (
    <ScrollAreaPrimitive.Scrollbar
      data-slot="scroll-area-scrollbar"
      orientation={orientation}
      className="flex p-0.5 opacity-0 transition-opacity delay-300 duration-150 data-hovering:opacity-100 data-hovering:delay-0 data-scrolling:opacity-100 data-scrolling:delay-0 data-[orientation=horizontal]:h-2.5 data-[orientation=horizontal]:flex-col data-[orientation=vertical]:w-2.5 motion-reduce:transition-none"
    >
      <ScrollAreaPrimitive.Thumb data-slot="scroll-area-thumb" className="flex-1 rounded-full bg-foreground/20" />
    </ScrollAreaPrimitive.Scrollbar>
  )
}
