import { Tooltip as TooltipPrimitive } from "@base-ui/react/tooltip"

import type { SessionSummary } from "@/lib/api-types"

/**
 * One tooltip shared by every day of a grid, and one by every walk bar of the week: each day is a
 * `TooltipPrimitive.Trigger handle={dayTip} payload={day}` and the single popup draws whichever the pointer rests
 * on. One popup instead of 42 (or a few dozen bars) keeps moving across the calendar cheap.
 */
export const dayTip = TooltipPrimitive.createHandle<string>()
export const sessionTip = TooltipPrimitive.createHandle<SessionSummary>()
