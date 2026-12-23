/**
 * Walks coloured by average speed, light to deep orange along the chart ramp: an easy stroll reads pale, a brisk
 * walk deep. Five fixed bands (not scaled to the week) so a colour means the same speed in every week.
 */
export const SPEED_BANDS = [
  { from: 0, bg: "bg-chart-1" },
  { from: 2.5, bg: "bg-chart-2" },
  { from: 3.2, bg: "bg-chart-3" },
  { from: 4, bg: "bg-chart-4" },
  { from: 5, bg: "bg-chart-5" },
] as const

export function speedBand(kmh: number) {
  return [...SPEED_BANDS].reverse().find((b) => kmh >= b.from) ?? SPEED_BANDS[0]
}
