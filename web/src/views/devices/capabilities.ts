import type { Capabilities, Driver } from "@/lib/api-types"
import { formatSpeed, formatSpeedValue, type Units } from "@/lib/format"

/** What a connected treadmill can do, as short sentences for people (the API's flags mean nothing to them). */
export function capabilityWords(caps: Capabilities, units: Units): string[] {
  const words: string[] = []
  if (caps.canSetSpeed) {
    words.push(`Speed from ${formatSpeedValue(caps.minSpeedKmh, units)} to ${formatSpeed(caps.maxSpeedKmh, units)}, set from Tread`)
  } else {
    words.push(`Speed up to ${formatSpeed(caps.maxSpeedKmh, units)}, set with its own remote`)
  }
  if (caps.canStart && caps.canPause) words.push("Starts and pauses from Tread")
  else if (caps.canStart) words.push("Starts from Tread; pause it with its remote")
  else words.push("Start and stop it with its remote; Tread records the walk")
  words.push(caps.reportsSteps ? "Counts your steps itself" : "Steps are worked out from distance and your stride length")
  if (caps.reportsEnergy) words.push("Reports the energy you burn")
  return words
}

/** How a driver reaches its treadmill. */
export const TRANSPORT: Record<Driver["transport"], string> = {
  bluetoothLe: "Bluetooth LE",
  virtual: "No hardware",
  other: "Other connection",
}

/**
 * Signal strength from RSSI in dBm, as a 0–1 share for a Meter and a word. Walking pads sit a metre or two from
 * the Mac: -50 is excellent, under -85 connections start to drop.
 */
export function signal(rssi: number): { share: number; word: string } {
  const share = Math.min(1, Math.max(0.05, (rssi + 95) / 50))
  return { share, word: rssi >= -60 ? "Strong" : rssi >= -75 ? "Good" : rssi >= -85 ? "Weak" : "Very weak" }
}
