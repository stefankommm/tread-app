/**
 * How much of the goal a day reached, as five heat levels, measured against the goal and not against the busiest
 * day (so a month of lazy days stays pale): 0 nothing, 1 under 25%, 2 under 60%, 3 under 100%, 4 goal reached.
 */
export type HeatLevel = 0 | 1 | 2 | 3 | 4

export function heatLevel(steps: number, goal: number): HeatLevel {
  if (steps <= 0) return 0
  const r = goal > 0 ? steps / goal : 1
  return r >= 1 ? 4 : r >= 0.6 ? 3 : r >= 0.25 ? 2 : 1
}

/** The fill of each level (index.css --heat-0..4). Full class names, so Tailwind finds them. */
export const HEAT_BG = ["bg-heat-0", "bg-heat-1", "bg-heat-2", "bg-heat-3", "bg-heat-4"] as const

/** Words for a level, for a legend or a tooltip. */
export const HEAT_LABEL = ["No steps", "Under a quarter of the goal", "Under 60% of the goal", "Almost there", "Goal reached"] as const
