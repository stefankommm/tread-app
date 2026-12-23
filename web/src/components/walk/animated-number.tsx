import { useEffect } from "react"
import { animate, motion, useMotionValue, useReducedMotion, useTransform } from "motion/react"

import { formatSteps } from "@/lib/format"
import { cn } from "@/lib/utils"

/**
 * A number that counts to its new value (600ms on the panel easing) instead of jumping. Tabular figures keep the
 * digits from jittering while it counts. Reduced motion: it jumps.
 *
 *   <AnimatedNumber value={steps} className="text-hero" />
 *   <AnimatedNumber value={km} format={(v) => v.toFixed(2)} />
 *
 * `fromZero` counts up from 0 on mount (the Today hero, once per visit); otherwise it starts at its value.
 */
export function AnimatedNumber({
  value,
  format = formatSteps,
  fromZero = false,
  duration = 0.6,
  className,
}: {
  value: number
  format?: (value: number) => string
  fromZero?: boolean
  duration?: number
  className?: string
}) {
  const reduced = useReducedMotion()
  const motionValue = useMotionValue(fromZero && !reduced ? 0 : value)
  const text = useTransform(motionValue, (v) => format(v))
  useEffect(() => {
    if (reduced) {
      motionValue.jump(value)
      return
    }
    const controls = animate(motionValue, value, { duration: fromZero && motionValue.get() === 0 ? 1.1 : duration, ease: [0.32, 0.72, 0, 1] })
    return () => controls.stop()
  }, [motionValue, value, reduced, duration, fromZero])
  return <motion.span className={cn("tabular-nums", className)}>{text}</motion.span>
}
