import { ChevronLeft, ChevronRight } from "lucide-react"
import type { ReactElement, ReactNode } from "react"

import { Button } from "@/components/ui/button"
import { Kbd, KbdGroup } from "@/components/ui/kbd"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"

/** A control with its name and keyboard shortcut in a tooltip. */
export function ShortcutTip({ label, keys, children }: { label: ReactNode; keys: string[]; children: ReactElement }) {
  return (
    <Tooltip>
      <TooltipTrigger render={children} />
      <TooltipContent>
        {label}
        <KbdGroup>
          {keys.map((k) => (
            <Kbd key={k}>{k}</Kbd>
          ))}
        </KbdGroup>
      </TooltipContent>
    </Tooltip>
  )
}

/**
 * [‹] [Today] [›] left of the period title (VybookujTo's PeriodPager). Today stays in place, greyed out, while the
 * period on screen holds today, so the arrows never jump under the pointer.
 */
export function PeriodPager({
  unit,
  isCurrent,
  canPrev,
  canNext,
  onPrev,
  onToday,
  onNext,
}: {
  unit: "month" | "week"
  isCurrent: boolean
  canPrev: boolean
  canNext: boolean
  onPrev: () => void
  onToday: () => void
  onNext: () => void
}) {
  const prev = unit === "month" ? "Previous month" : "Previous week"
  const next = unit === "month" ? "Next month" : "Next week"
  return (
    <div className="-ml-2 mr-1.5 flex items-center">
      <ShortcutTip label={prev} keys={["["]}>
        <Button aria-label={prev} variant="ghost" size="icon" disabled={!canPrev} onClick={onPrev}>
          <ChevronLeft />
        </Button>
      </ShortcutTip>
      <ShortcutTip label="Go to today" keys={["T"]}>
        <Button variant="ghost" className="px-2" disabled={isCurrent} onClick={onToday}>
          Today
        </Button>
      </ShortcutTip>
      <ShortcutTip label={next} keys={["]"]}>
        <Button aria-label={next} variant="ghost" size="icon" disabled={!canNext} onClick={onNext}>
          <ChevronRight />
        </Button>
      </ShortcutTip>
    </div>
  )
}

/** Month | Week, held at the header's true centre. */
export function ViewSwitch({ view, onChange }: { view: "month" | "week"; onChange: (view: "month" | "week") => void }) {
  return (
    <ToggleGroup
      variant="segmented"
      aria-label="View"
      value={[view]}
      onValueChange={([v]) => v && onChange(v as "month" | "week")}
    >
      <ToggleGroupItem value="month" aria-keyshortcuts="M" className="px-3.5">
        Month
      </ToggleGroupItem>
      <ToggleGroupItem value="week" aria-keyshortcuts="W" className="px-3.5">
        Week
      </ToggleGroupItem>
    </ToggleGroup>
  )
}
