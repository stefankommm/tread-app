/**
 * The speed a walk's trail (LiveSession.speedTrail) ended on before the belt slowed down for a pause: from its last
 * moving point back through the points that fell. A pause shows this; the trail's very last point is the slow-down.
 */
export function heldSpeed(trail: readonly number[]): number | null {
  let i = trail.findLastIndex((v) => v > 0)
  if (i < 0) return null
  while (i > 0 && trail[i - 1] > trail[i]) i--
  return trail[i]
}
