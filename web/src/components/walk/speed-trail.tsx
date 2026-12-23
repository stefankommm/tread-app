import { useId } from "react"

import { cn } from "@/lib/utils"

/** A smooth path through the points (Catmull-Rom turned into cubic Béziers), in the 0..100 × 0..100 box. */
function smoothPath(points: [number, number][]): string {
  if (points.length === 0) return ""
  let d = `M${points[0][0]},${points[0][1]}`
  for (let i = 0; i < points.length - 1; i++) {
    const [x0, y0] = points[Math.max(0, i - 1)]
    const [x1, y1] = points[i]
    const [x2, y2] = points[i + 1]
    const [x3, y3] = points[Math.min(points.length - 1, i + 2)]
    d += ` C${x1 + (x2 - x0) / 6},${y1 + (y2 - y0) / 6} ${x2 - (x3 - x1) / 6},${y2 - (y3 - y1) / 6} ${x2},${y2}`
  }
  return d
}

/**
 * A sparkline: a soft orange area under a line, scaled between `min` and `max` (default: the values' own range
 * with a little room above and below, so small changes of speed still show). `live` adds a glowing dot on the
 * newest point. Decorative; say the numbers elsewhere.
 *
 *   <SpeedTrail values={session.speedTrail} live={running} className="h-12" />
 *
 * It stretches to its box: give it a height (and a width, or let it fill its parent). With fewer than two values
 * it draws a flat dashed baseline.
 */
export function SpeedTrail({
  values,
  min,
  max,
  live = false,
  className,
}: {
  values: number[]
  min?: number
  max?: number
  live?: boolean
  className?: string
}) {
  const id = useId()
  const low = min ?? Math.max(0, Math.min(...values) - 0.6)
  const top = Math.max(max ?? Math.max(...values) + 0.4, low + 0.5)
  const n = values.length
  const points: [number, number][] = values.map((v, i) => [n === 1 ? 100 : (i / (n - 1)) * 100, 96 - ((Math.min(top, Math.max(low, v)) - low) / (top - low)) * 88])
  const line = smoothPath(points)
  const head = points[points.length - 1]
  return (
    <div aria-hidden className={cn("relative h-12 w-full", className)}>
      <svg viewBox="0 0 100 100" preserveAspectRatio="none" className="absolute inset-0 size-full overflow-visible">
        <defs>
          <linearGradient id={`${id}-fill`} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor="var(--primary)" stopOpacity="0.22" />
            <stop offset="100%" stopColor="var(--primary)" stopOpacity="0" />
          </linearGradient>
        </defs>
        {n < 2 ? (
          <line x1="0" x2="100" y1="96" y2="96" stroke="var(--border)" strokeWidth="1.5" strokeDasharray="3 4" vectorEffect="non-scaling-stroke" />
        ) : (
          <>
            <path d={`${line} L100,100 L0,100 Z`} fill={`url(#${id}-fill)`} />
            <path d={line} fill="none" stroke="var(--primary)" strokeWidth="1.75" strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke" />
          </>
        )}
      </svg>
      {live && head && n >= 2 && (
        <span className="absolute size-2 -translate-1/2 rounded-full bg-primary shadow-[0_0_0_3px_color-mix(in_oklab,var(--primary)_25%,transparent)]" style={{ left: `${head[0]}%`, top: `${head[1]}%` }} />
      )}
    </div>
  )
}
