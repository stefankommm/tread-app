import { cn } from "@/lib/utils"

/**
 * A state as a 6px dot before neutral words (VybookujTo, calm: colour lives on a mark, never on the sentence).
 * Decorative: the words beside it say the state.
 *
 *   neutral      nothing going on: not connected, idle
 *   live         activity: the belt is moving, a walk is open (the brand orange); `pulse` while it moves
 *   goal         the day's goal is reached (green means only this)
 *   warning      needs attention soon: reconnecting, Bluetooth off
 *   destructive  broken: the app is not answering, a connection failed
 */
const TONE = {
  neutral: "bg-muted-foreground/45",
  live: "bg-primary",
  goal: "bg-goal",
  warning: "bg-warning",
  destructive: "bg-destructive",
} as const

export type StateTone = keyof typeof TONE

export function StateDot({ tone, pulse = false, className }: { tone: StateTone; pulse?: boolean; className?: string }) {
  return (
    <span aria-hidden data-slot="state-dot" className={cn("relative inline-flex size-1.5 shrink-0", className)}>
      {pulse && <span className={cn("absolute inset-0 rounded-full opacity-60 motion-safe:animate-ping", TONE[tone])} />}
      <span className={cn("relative inline-block size-1.5 rounded-full", TONE[tone])} />
    </span>
  )
}
