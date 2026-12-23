import { Check } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * A day's progress as a small mark: an orange arc while under the goal, a filled green check once it is reached.
 * Decorative (the words beside it say the numbers). 16px by default; size it with `className` ("size-5").
 *
 *   <GoalMark ratio={day.steps / day.goal} />
 */
export function GoalMark({ ratio, className }: { ratio: number; className?: string }) {
  if (ratio >= 1) {
    return (
      <span aria-hidden className={cn("flex size-4 shrink-0 items-center justify-center rounded-full bg-goal text-background", className)}>
        <Check className="size-[62%]" strokeWidth={3.5} />
      </span>
    )
  }
  const r = 6
  const c = 2 * Math.PI * r
  return (
    <svg viewBox="0 0 16 16" className={cn("size-4 shrink-0 -rotate-90", className)} aria-hidden>
      <circle cx="8" cy="8" r={r} fill="none" strokeWidth="2.5" stroke="var(--ring-track)" />
      {ratio > 0 && (
        <circle
          cx="8"
          cy="8"
          r={r}
          fill="none"
          strokeWidth="2.5"
          stroke="var(--primary)"
          strokeLinecap="round"
          strokeDasharray={c}
          strokeDashoffset={c * (1 - Math.max(0.04, ratio))}
        />
      )}
    </svg>
  )
}
