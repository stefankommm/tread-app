import type { ComponentProps, ReactNode } from "react"
import { AlertTriangle } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * The one tinted notice: an icon, a message and an optional action.
 *
 * tone
 *   destructive  something failed or is gone (deleted elsewhere, couldn't load)
 *   attention    amber: needs a decision or is incomplete (a newer save, a
 *                room short of seats, a duplicate). Strips are /10, boxes /5:
 *                a strip under the header blocks the page, a box only flags.
 *   neutral      a state worth saying, nothing wrong (cancelled, archived,
 *                read-only)
 *   info         sky: a fact about sharing ("Shared" notes)
 *
 * layout
 *   strip  full-bleed band under the page header (border-b, px-4 py-1.5). `edge="top"` puts the border on top instead, for
 *          the band pinned above a dialog footer.
 *   box    a rounded notice inside a section (rounded-md, px-3 py-2).
 *
 * The message has a 14rem flex basis, so when the row is too narrow for the
 * message and the action side by side (a phone), the action wraps under the
 * message, lined up with its text, instead of squeezing the sentence into a
 * one-word column.
 *
 * icon: AlertTriangle by default for destructive and attention; pass the
 * concept's own glyph only when it names the thing (CalendarX for a deleted
 * event, CircleSlash for cancelled, Link2Off for a link), or `null` for none.
 * Neutral and info have no default icon.
 *
 * Colour is on the glyph and the faint surface only; the words are always
 * foreground at regular weight (round 5, calm: a red sentence in a red box
 * on a red border said one thing three times). Glyphs: red destructive,
 * amber attention, sky info, muted neutral.
 */
export type CalloutTone = "destructive" | "attention" | "neutral" | "info"
export type CalloutLayout = "strip" | "box"

const TONE: Record<CalloutTone, { strip: string; box: string; glyph: string }> = {
  destructive: {
    strip: "border-destructive/20 bg-destructive/[0.04] text-foreground",
    box: "border-destructive/20 bg-destructive/[0.04] text-foreground",
    glyph: "text-destructive",
  },
  attention: {
    strip: "border-amber-500/25 bg-amber-500/[0.07] text-foreground",
    box: "border-amber-500/25 bg-amber-500/[0.05] text-foreground",
    glyph: "text-amber-600 dark:text-amber-400",
  },
  neutral: {
    strip: "border-border bg-muted/60 text-muted-foreground",
    box: "border-border bg-muted/60 text-muted-foreground",
    glyph: "",
  },
  info: {
    strip: "border-sky-500/25 bg-sky-500/[0.07] text-foreground",
    box: "border-sky-500/25 bg-sky-500/[0.06] text-foreground",
    glyph: "text-sky-700 dark:text-sky-300",
  },
}

const LAYOUT: Record<CalloutLayout, string> = {
  strip: "flex-wrap justify-between gap-x-3 gap-y-1.5 px-4 py-1.5",
  box: "flex-wrap justify-between gap-x-3 gap-y-2 rounded-md border px-3 py-2",
}

export function Callout({
  tone,
  layout = "box",
  edge = "bottom",
  icon,
  action,
  className,
  children,
  ...props
}: Omit<ComponentProps<"div">, "children"> & {
  tone: CalloutTone
  layout?: CalloutLayout
  /** Strip only: which edge carries the border. */
  edge?: "top" | "bottom"
  /** Leading glyph; `undefined` = the tone's default, `null` = none. */
  icon?: ReactNode
  /** A button (size="sm") on the trailing edge. */
  action?: ReactNode
  children: ReactNode
}) {
  const glyph = icon === undefined
    ? (tone === "destructive" || tone === "attention" ? <AlertTriangle aria-hidden /> : null)
    : icon
  return (
    <div
      data-slot="callout"
      data-tone={tone}
      className={cn(
        "flex items-center text-body",
        LAYOUT[layout],
        TONE[tone][layout],
        layout === "strip" && (edge === "top" ? "border-t" : "border-b"),
        className,
      )}
      {...props}
    >
      <div className="flex min-w-0 flex-[1_1_14rem] items-start gap-2">
        {glyph && (
          <span className={cn("mt-px flex shrink-0 [&>svg]:size-3.5", TONE[tone].glyph)} aria-hidden>
            {glyph}
          </span>
        )}
        <div className="min-w-0 flex-1">{children}</div>
      </div>
      {action && (
        // Wrapped under the message on a phone: indented to the text, past the icon.
        <div className={cn("flex shrink-0 flex-wrap items-center gap-2", glyph && "max-sm:ml-5.5")}>{action}</div>
      )}
    </div>
  )
}
