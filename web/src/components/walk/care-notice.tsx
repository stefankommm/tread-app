import { Link } from "@tanstack/react-router"
import { Coffee, Droplet, ShieldAlert, X } from "lucide-react"
import type { ReactNode } from "react"

import { Button } from "@/components/ui/button"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { useReminder, wantCareCard, type Reminder } from "@/hooks/use-maintenance"
import type { AppState, BeltRun } from "@/lib/api-types"
import { formatDuration } from "@/lib/format"
import { cn } from "@/lib/utils"

/**
 * The quiet line under Today's treadmill card: lubrication due or overdue, or the warranty in its last months, with
 * the way to the Care card and a dismiss (until the state changes). Its line is always kept, so nothing moves when a
 * reminder comes or goes. "soon" never shows here: only on the Care card.
 */
export function ReminderLine({ app, className }: { app: AppState | null; className?: string }) {
  const reminder = useReminder(app)
  return (
    // Text from the left, the way to Care and the dismiss held at the right: one reminder replacing another moves nothing.
    <div className={cn("flex h-7 min-w-0 items-center gap-1.5 px-1 text-ui text-muted-foreground", className)}>
      {reminder && (
        <>
          <ReminderIcon reminder={reminder} className="size-3.5 shrink-0 text-warning" />
          <span className="min-w-0 flex-1 truncate">{reminder.text}</span>
          <Link
            to="/devices"
            onClick={wantCareCard}
            // WebKit leaves links out of Tab unless the Mac's "Keyboard navigation" is on: an explicit tabindex keeps it reachable.
            tabIndex={0}
            className="shrink-0 rounded-sm text-foreground underline decoration-border underline-offset-2 outline-none focus-ring hover:decoration-current"
          >
            Care
          </Link>
          <Button variant="ghost" size="icon-xs" className="ml-0.5 text-muted-foreground" aria-label={`Dismiss: ${reminder.text}`} title="Dismiss" onClick={reminder.dismiss}>
            <X />
          </Button>
        </>
      )}
    </div>
  )
}

function ReminderIcon({ reminder, className }: { reminder: Reminder; className?: string }) {
  return reminder.kind === "warranty" ? <ShieldAlert aria-hidden className={className} /> : <Droplet aria-hidden className={className} />
}

/**
 * The small mark in the menu bar view: the same reminder as Today's line, as one icon at the end of the distance line,
 * in a place kept while a treadmill is connected (the footer has no room: the treadmill's name would shrink to a letter).
 * A click opens the main window. Dismissed on Today, it is gone here too (the two pages share the storage).
 */
export function CareMark({ app, onOpen, className }: { app: AppState | null; onOpen: () => void; className?: string }) {
  const reminder = useReminder(app)
  // Its place is kept while a treadmill is connected (only then can a reminder come); without one the connection's
  // words (a problem, "No access") need the room.
  if (!app?.maintenance && !reminder) return null
  return (
    <span className={cn("flex size-6 shrink-0 items-center justify-center", className)}>
      {reminder && (
        // 14px in the warning colour, legible at a glance and still one quiet icon; what it means on hover.
        <Tooltip>
          <TooltipTrigger
            render={
              <Button variant="ghost" size="icon-xs" className="text-warning hover:text-warning [&_svg:not([class*='size-'])]:size-3.5" aria-label={`${reminder.text}. Open Tread`} onClick={onOpen} />
            }
          >
            <ReminderIcon reminder={reminder} />
          </TooltipTrigger>
          <TooltipContent side="left">{reminder.text}</TooltipContent>
        </Tooltip>
      )}
    </span>
  )
}

/**
 * The bottom line of Today's treadmill card: the key hints, or, once the belt has run past Settings'
 * break advice (AppState.beltRun), "The belt has run 1 h 04 min without a break" with what that means in a tip.
 * Advice only: the belt is never stopped. One line of fixed height either way.
 */
export function BreakAdviceLine({ beltRun, children }: { beltRun: BeltRun | null; children: ReactNode }) {
  return (
    <div className="flex h-5 min-w-0 items-center justify-center">
      {beltRun?.advisoryPassed ? (
        <Tooltip>
          <TooltipTrigger
            render={<p role="status" className="flex min-w-0 cursor-default items-center gap-1.5 text-ui text-foreground tabular-nums" />}
          >
            <Coffee aria-hidden className="size-3.5 shrink-0 text-warning" />
            <span className="truncate">
              The belt has run {formatDuration(beltRun.seconds)} without a break
            </span>
          </TooltipTrigger>
          <TooltipContent className="max-w-64 text-ui">
            A 15 to 30 minute break is good for you and for the treadmill. Pauses of 10 minutes or more start the count again. Tread never stops the
            belt by itself.
          </TooltipContent>
        </Tooltip>
      ) : (
        children
      )}
    </div>
  )
}
