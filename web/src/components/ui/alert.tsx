// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { createContext, useContext, type ComponentProps, type ReactNode } from "react"
import { AlertTriangle, Info } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * The calm notice: a glyph, a title, a muted description, an optional action.
 * Colour is on the glyph only; the surface is neutral, the words foreground
 * at 400 (round 5, calm). Callout keeps its tint for page notices.
 *
 *   <Alert layout="band" variant="error" role="status">
 *     <AlertTitle>Priestory sú obsadené</AlertTitle>
 *     <AlertDescription>…who holds them…</AlertDescription>
 *     <AlertAction><Button variant="outline" size="sm">Zmeniť priestory</Button></AlertAction>
 *   </Alert>
 *
 * layout   inline (default): a rounded white surface, hairline edge. band: a
 *          full-bleed grey strip ruled on top (between a dialog's body and
 *          footer: FormDialog's `notice` and `error`).
 * variant  default (no glyph) | error (red AlertTriangle) | warning (amber
 *          AlertTriangle) | info (sky Info): only the glyph's colour changes.
 * icon     overrides the variant's glyph; `null` for none.
 * role     none by default: "alert" for a failure to hear now, "status" else.
 *
 * Title and description stack in the text column; AlertAction sits at the
 * end, centred, and below 32rem of the Alert's width drops under the text.
 * An inline title is a sentence and wraps like one (text-pretty); a band's
 * short title is balanced. AlertContent takes the Alert's whole width under
 * the text, the glyph's column too: a list of rows with their own actions
 * (the duplicates panel), 10px under the title.
 *
 *   <Alert variant="warning">
 *     <AlertTitle>Možná duplicita</AlertTitle>
 *     <AlertContent className="flex flex-col items-start gap-2"><ul>…</ul></AlertContent>
 *   </Alert>
 */
export type AlertVariant = "default" | "error" | "warning" | "info"
export type AlertLayout = "inline" | "band"

const GLYPH: Record<AlertVariant, string> = {
  default: "text-muted-foreground",
  error: "text-destructive",
  warning: "text-amber-600 dark:text-amber-400",
  info: "text-sky-700 dark:text-sky-300",
}

const LAYOUT: Record<AlertLayout, string> = {
  inline: "rounded-xl bg-card px-3.5 py-3 shadow-[inset_0_0_0_var(--hairline)_var(--edge)]",
  band: "border-t border-border bg-muted/40 px-6 py-3 in-data-[slot=bottom-sheet]:px-4",
}

const DEFAULT_ICON = { default: null, error: AlertTriangle, warning: AlertTriangle, info: Info }

// The action's column depends on whether there is a glyph column before the
// text; the title's wrapping on the layout.
const AlertContext = createContext<{ hasIcon: boolean; layout: AlertLayout }>({ hasIcon: false, layout: "inline" })

export function Alert({
  layout = "inline",
  variant = "default",
  icon,
  className,
  children,
  ...props
}: ComponentProps<"div"> & {
  layout?: AlertLayout
  variant?: AlertVariant
  /** The glyph before the text; defaults by variant (AlertTriangle, Info), `null` for none. */
  icon?: ReactNode | null
}) {
  const Default = DEFAULT_ICON[variant]
  const glyph = icon === undefined ? Default && <Default /> : icon
  return (
    <div
      data-slot="alert"
      data-layout={layout}
      data-variant={variant}
      className={cn(
        "@container/alert grid w-full items-start gap-x-3 gap-y-0.5 text-body text-foreground",
        glyph
          ? "grid-cols-[auto_minmax(0,1fr)] has-[>[data-slot=alert-action]]:grid-cols-[auto_minmax(0,1fr)_auto]"
          : "grid-cols-[minmax(0,1fr)] has-[>[data-slot=alert-action]]:grid-cols-[minmax(0,1fr)_auto]",
        LAYOUT[layout],
        className,
      )}
      {...props}
    >
      {glyph && (
        <span aria-hidden className={cn("row-span-2 flex h-5 items-center [&>svg]:size-4", GLYPH[variant])}>
          {glyph}
        </span>
      )}
      <AlertContext.Provider value={{ hasIcon: !!glyph, layout }}>{children}</AlertContext.Provider>
    </div>
  )
}

// The text column, whatever else the grid holds: auto-placed, a description
// beside an action slid into the action's column and pushed it down.
const textColumn = (hasIcon: boolean) => (hasIcon ? "col-start-2" : "col-start-1")

export function AlertTitle({ className, ...props }: ComponentProps<"div">) {
  const { hasIcon, layout } = useContext(AlertContext)
  return (
    <div
      data-slot="alert-title"
      className={cn("text-body text-foreground", layout === "band" ? "text-balance" : "text-pretty", textColumn(hasIcon), className)}
      {...props}
    />
  )
}
export function AlertDescription({ className, ...props }: ComponentProps<"div">) {
  const { hasIcon } = useContext(AlertContext)
  return <div data-slot="alert-description" className={cn("mt-0.5 text-ui text-muted-foreground", textColumn(hasIcon), className)} {...props} />
}

/** The Alert's whole width under its text (the glyph's column too): rows with their own actions. */
export function AlertContent({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="alert-content" className={cn("col-span-full mt-2.5 min-w-0", className)} {...props} />
}

/** Buttons at the Alert's end (e.g. «Zmeniť priestory»); under the text when the Alert is narrower than 32rem. */
export function AlertAction({ className, ...props }: ComponentProps<"div">) {
  const { hasIcon } = useContext(AlertContext)
  return (
    <div
      data-slot="alert-action"
      className={cn(
        "row-span-2 flex items-center gap-2 self-center @max-[32rem]/alert:row-span-1 @max-[32rem]/alert:row-start-3 @max-[32rem]/alert:mt-2 @max-[32rem]/alert:self-start",
        hasIcon ? "col-start-3 @max-[32rem]/alert:col-start-2" : "col-start-2 @max-[32rem]/alert:col-start-1",
        className,
      )}
      {...props}
    />
  )
}
