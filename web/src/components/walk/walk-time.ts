import { durationParts, formatDuration } from "@/lib/format"

/**
 * Belt time beside walking time: "belt ran 52 min", or null when the two are within a minute of each other. The pad
 * counts real footfalls, so a belt left running with nobody on it adds belt time (activeSeconds) but no walking
 * time (walkingSeconds). Walking time is the figure shown everywhere; belt time only where it says something.
 * `compact` writes an hour or more as a stat does ("belt ran 1:42 h"), for a narrow cell.
 */
export function beltTimeNote(t: { activeSeconds: number; walkingSeconds: number }, { compact = false } = {}): string | null {
  if (t.activeSeconds - t.walkingSeconds <= 60) return null
  const d = durationParts(t.activeSeconds)
  return `belt ran ${compact ? `${d.value}\u00a0${d.unit}` : formatDuration(t.activeSeconds)}`
}
