import type { ComponentProps, ReactNode } from "react"

import { cn } from "@/lib/utils"

/**
 * A dashed hole you can fill: the one look for "this is missing, click to
 * add it".
 *
 * tone
 *   attention  required and missing (no client, no rooms, no capacity,
 *              no responsible person, no hold date): a neutral dashed
 *              outline, the glyph alone amber, the words foreground at 400
 *              (round 14, EP-10: no amber edge, no amber words, no fill)
 *   neutral    muted words, upright, in a dashed outline: optional
 *              (notes, a contact person; also the static EmptyState
 *              `inline` form). Never italic (round 14, calm).
 *   quiet      no border at all, for an optional slot whose dashed outline
 *              would read as "missing" (attachments: the outline appears only
 *              while a file is dragged over)
 *
 * It renders a `<button type="button">` by default, so it can be a Popover
 * or Dialog trigger directly (`render={<EmptySlot … />}`); `as="div"` for the
 * read-only form (someone without edit rights sees the same gap, inert).
 *
 * size: `default` fills the width (py-2.5, centred); `sm` hugs its content,
 * left-aligned (py-1.5), for a slot inside a row or notice.
 *
 * Rule: a dashed slot for an actionable field; plain muted text
 * (MissingValue) for a missing value inside a list, card or table.
 */
export type EmptySlotTone = "attention" | "neutral" | "quiet"

const BASE =
  "flex items-center gap-2 rounded-md px-2 text-body transition-colors [&_svg]:size-3.5 [&_svg]:shrink-0"

const TONE: Record<EmptySlotTone, string> = {
  attention: "border border-dashed border-border font-normal text-foreground [&_svg]:text-amber-600 dark:[&_svg]:text-amber-400",
  neutral: "border border-dashed border-muted-foreground/50 text-muted-foreground",
  // Full muted: at /80 it was 3.6:1 (round 5).
  quiet: "text-muted-foreground",
}

/** Hover feedback, only when it's a control. */
const TONE_INTERACTIVE: Record<EmptySlotTone, string> = {
  attention: "hover:bg-muted/60",
  neutral: "hover:border-muted-foreground/80 hover:text-foreground",
  quiet: "hover:bg-muted/60 hover:text-foreground",
}

const SIZE = {
  default: "w-full justify-center py-2.5",
  sm: "w-fit justify-start py-1.5 text-left",
} as const

type SlotOwnProps = {
  tone: EmptySlotTone
  size?: keyof typeof SIZE
  /** Leading glyph (sized by the slot: size-3.5). */
  icon?: ReactNode
}

type ButtonSlotProps = SlotOwnProps & { as?: "button" } & ComponentProps<"button">
type StaticSlotProps = SlotOwnProps & { as: "div" } & ComponentProps<"div">

export function EmptySlot(props: ButtonSlotProps | StaticSlotProps) {
  if (props.as === "div") {
    const { tone, size = "default", icon, className, children, as: _as, ...rest } = props
    return (
      <div data-slot="empty-slot" className={cn(BASE, TONE[tone], SIZE[size], className)} {...rest}>
        {icon}
        {children}
      </div>
    )
  }
  const { tone, size = "default", icon, className, children, as: _as, type = "button", ...rest } = props
  return (
    <button
      data-slot="empty-slot"
      type={type}
      className={cn(
        BASE,
        TONE[tone],
        SIZE[size],
        TONE_INTERACTIVE[tone],
        "outline-none focus-ring disabled:cursor-default disabled:opacity-50",
        className,
      )}
      {...rest}
    >
      {icon}
      {children}
    </button>
  )
}

/**
 * A missing value inside a list, card or table cell: "No contact person yet",
 * "No email yet". Plain muted text at the surrounding size (text-body by
 * default), upright; no dashed chip, no placeholder tile.
 */
export function MissingValue({
  className,
  as: Tag = "span",
  ...props
}: Omit<ComponentProps<"span">, "ref"> & { as?: "span" | "p" }) {
  return <Tag data-slot="missing-value" className={cn("text-body text-muted-foreground", className)} {...props} />
}
