import type { InclineInfo, LiveSession, SessionSummary } from "@/lib/api-types"
import { formatEnergy } from "@/lib/format"

/** The incline as people read it: "3 %", "2.5 %". */
export function formatIncline(percent: number): string {
  const rounded = Math.round(percent * 10) / 10
  return `${Number.isInteger(rounded) ? rounded : rounded.toFixed(1)} %`
}

/** The one short line under the incline switch, on Devices and in Today's tip. */
export const INCLINE_HINT = "Turn it on when you raise the incline by hand. The treadmill cannot sense it, so Tread uses it to correct the energy."

/** "Incline 3 %"; "Incline" when the height is not known. */
export function inclineLabel(info: Pick<InclineInfo, "maxPercent">): string {
  return info.maxPercent ? `Incline ${formatIncline(info.maxPercent)}` : "Incline"
}

type Energies = Pick<SessionSummary | LiveSession, "energyKcal" | "deviceEnergyKcal" | "inclinePercent" | "inclineMixed">

/** Tread's energy and the treadmill's own differ (as shown, in whole kcal). Never a second figure when equal. */
export function energiesDiffer(s: Energies): boolean {
  return Math.round(s.energyKcal) !== Math.round(s.deviceEnergyKcal)
}

/**
 * A finished walk's energy note, when Tread's figure is not the treadmill's: "Energy includes the 3 % incline. The
 * treadmill counted 160 kcal." Null when they are the same.
 */
export function energyNote(s: Energies): string | null {
  if (!energiesDiffer(s)) return null
  const counted = `The treadmill counted ${formatEnergy(s.deviceEnergyKcal)}.`
  if (s.inclineMixed) return `Part of the walk was on an incline, which the energy includes. ${counted}`
  if (s.inclinePercent > 0) return `Energy includes the ${formatIncline(s.inclinePercent)} incline. ${counted}`
  return counted
}

/**
 * The live walk's one incline line, kept in place for the whole walk on a treadmill whose incline matters: what the
 * walk is recorded at and, when Tread's energy is not the treadmill's, what the treadmill counted.
 */
export function liveInclineLine(s: Energies, incline: InclineInfo | null, energy: boolean): string {
  const counted = energy && energiesDiffer(s) ? ` · the treadmill counted ${formatEnergy(s.deviceEnergyKcal)}` : ""
  const nowOn = !!incline?.on && incline.appliedPercent > 0
  if (s.inclineMixed) return `Partly on an incline${counted}`
  if (s.inclinePercent > 0 || nowOn) {
    const at = formatIncline(nowOn ? incline!.appliedPercent : s.inclinePercent)
    return counted ? `${at} incline${counted}` : energy ? `${at} incline · Tread adds it to the energy` : `${at} incline`
  }
  return energy ? "Flat · energy as the treadmill counts it" : "Flat"
}
