import { CalendarHeart } from "lucide-react"

import { Button } from "@/components/ui/button"

/**
 * Laid over a month or week with no steps at all: the grid stays visible underneath (it is still the calendar), and
 * the card says why it is blank and what to do. Pointer events pass through everywhere but the card.
 */
export function EmptyPeriod({
  view,
  current,
  title,
  hasHistory,
  onToday,
  onAdd,
}: {
  view: "month" | "week"
  current: boolean
  title: string
  hasHistory: boolean
  onToday: () => void
  onAdd: () => void
}) {
  const period = view === "month" ? "month" : "week"
  return (
    <div className="pointer-events-none absolute inset-x-0 top-7 bottom-10 z-10 flex items-center justify-center p-6">
      <div className="pointer-events-auto flex max-w-sm flex-col items-center gap-3 rounded-2xl border bg-popover/95 px-7 py-6 text-center shadow-floating-md backdrop-blur-sm animate-in duration-200 fade-in-0 zoom-in-[0.98] motion-reduce:animate-none">
        <span className="flex size-9 items-center justify-center rounded-lg bg-muted text-muted-foreground">
          <CalendarHeart className="size-4.5" />
        </span>
        <div className="grid gap-1">
          <p className="text-title">{!hasHistory ? "Your calendar starts with your first walk" : current ? `Nothing walked this ${period} yet` : `No steps in ${title}`}</p>
          <p className="text-body text-balance text-muted-foreground">
            {!hasHistory
              ? "Every day fills in by itself: treadmill walks as they happen, phone steps from Apple Health. Each day turns a deeper orange as it nears the goal."
              : current
                ? "Days fill in as you walk. Walked somewhere without the phone? Add the steps by hand."
                : `Nothing was recorded this ${period}. If you walked without the phone, you can still add the steps by hand.`}
          </p>
        </div>
        <div className="mt-1 flex gap-2">
          {!current && hasHistory && (
            <Button variant="outline" size="sm" onClick={onToday}>
              Back to today
            </Button>
          )}
          <Button variant={current || !hasHistory ? "outline" : "ghost"} size="sm" onClick={onAdd}>
            Add steps by hand
          </Button>
        </div>
      </div>
    </div>
  )
}
