import { useId, useState, type ReactNode } from "react"
import { motion, useReducedMotion } from "motion/react"

import { formatSteps } from "@/lib/format"
import { cn } from "@/lib/utils"

/**
 * The goal ring. One lap is the goal, drawn in the orange ramp with round caps; past the goal a second, deeper lap
 * runs over the first (capped at two laps). The laps sweep to a new value in 700ms. When the goal is reached while
 * the ring is on screen, a green halo blooms out once: a restrained celebration, nothing that keeps moving.
 *
 *   <StepRing value={steps} goal={goal} size={300} stroke={18}>
 *     <AnimatedNumber value={steps} className="text-hero" />
 *   </StepRing>
 *
 * `size` is the box and `stroke` the band, in px. Children sit in the centre. Screen readers get it as a meter.
 */
export function StepRing({
  value,
  goal,
  size = 280,
  stroke = 18,
  children,
  className,
}: {
  value: number
  goal: number
  size?: number
  stroke?: number
  children?: ReactNode
  className?: string
}) {
  const id = useId()
  const reduced = useReducedMotion()
  const r = (size - stroke) / 2
  const c = 2 * Math.PI * r
  const ratio = goal > 0 ? value / goal : 0
  const lap1 = Math.min(1, ratio)
  const lap2 = Math.min(1, Math.max(0, ratio - 1))
  const met = ratio >= 1

  // Crossing the goal while watching counts a bloom; arriving already over it does not.
  const [wasMet, setWasMet] = useState(met)
  const [blooms, setBlooms] = useState(0)
  if (met !== wasMet) {
    setWasMet(met)
    if (met) setBlooms(blooms + 1)
  }

  const circle = { cx: size / 2, cy: size / 2, r, fill: "none", strokeWidth: stroke } as const
  const sweep = { duration: reduced ? 0 : 0.7, ease: [0.32, 0.72, 0, 1] as const }
  return (
    <div
      role="meter"
      aria-valuemin={0}
      aria-valuemax={goal}
      aria-valuenow={Math.min(value, goal)}
      aria-valuetext={`${formatSteps(value)} of ${formatSteps(goal)} steps`}
      className={cn("relative grid shrink-0 place-items-center", className)}
      style={{ width: size, height: size }}
    >
      {blooms > 0 && (
        <motion.span
          key={blooms}
          aria-hidden
          className="pointer-events-none absolute inset-0 rounded-full"
          style={{ boxShadow: `0 0 0 ${stroke / 2}px var(--goal)` }}
          initial={{ opacity: 0.45, scale: 0.96 }}
          animate={{ opacity: 0, scale: 1.14 }}
          transition={{ duration: 1.6, ease: [0.32, 0.72, 0, 1] }}
        />
      )}
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="absolute inset-0 -rotate-90" aria-hidden>
        <defs>
          <linearGradient id={`${id}-lap`} x1="1" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor="var(--chart-3)" />
            <stop offset="100%" stopColor="var(--chart-1)" />
          </linearGradient>
        </defs>
        <circle {...circle} stroke="var(--ring-track)" />
        {lap1 > 0 && (
          <motion.circle
            {...circle}
            stroke={`url(#${id}-lap)`}
            strokeLinecap="round"
            strokeDasharray={c}
            initial={{ strokeDashoffset: c }}
            animate={{ strokeDashoffset: c * (1 - lap1) }}
            transition={sweep}
          />
        )}
        {lap2 > 0 && (
          <motion.circle
            {...circle}
            stroke="var(--chart-4)"
            strokeLinecap="round"
            strokeDasharray={c}
            initial={{ strokeDashoffset: c }}
            animate={{ strokeDashoffset: c * (1 - lap2) }}
            transition={sweep}
            className="drop-shadow-[0_0_3px_oklch(0_0_0/35%)]"
          />
        )}
      </svg>
      <div className="relative flex flex-col items-center text-center">{children}</div>
    </div>
  )
}
