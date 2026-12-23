import type { Capabilities } from "@/lib/api-types"

/** Four presets spread over the device's range in whole steps: 2, 3, 4, 5 on a 1–6 km/h pad. */
export function presetSpeeds(caps: Pick<Capabilities, "minSpeedKmh" | "maxSpeedKmh">): number[] {
  const lo = Math.max(caps.minSpeedKmh, Math.ceil(caps.minSpeedKmh + 0.5))
  const hi = Math.min(caps.maxSpeedKmh, Math.floor(caps.maxSpeedKmh - 0.5))
  if (hi <= lo) return [caps.minSpeedKmh, caps.maxSpeedKmh]
  return Array.from({ length: 4 }, (_, i) => Math.round((lo + ((hi - lo) * i) / 3) * 2) / 2)
}
