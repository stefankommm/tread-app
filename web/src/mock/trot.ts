/**
 * Trot's walks for the mock: ten made-up short walks on one evening (Trot ended a
 * walk at every Bluetooth drop) with 4,860 steps between them, counted by the pad.
 */
import type { SessionSummary } from "@/lib/api-types"
import { parseDayKey } from "@/lib/dates"

import { kcalPerMinute, type MockDay, newSessionId, round2, toIso } from "./history"

export const TROT_STEPS = 4860
// As the backend names imported walks: "Trot", and the device row they hang on is not listed with the treadmills.
export const TROT_DEVICE = { id: 9, name: "Trot" }
// Minutes of each walk; the first starts at 18:05, the others after a short break.
const WALKS = [4, 7, 3, 9, 5, 6, 8, 4, 7, 5]
const FIRST_START = 18 * 60 + 5
const KMH = 3.1

/** Adds Trot's walks to `day` (its hours and its sessions) and returns them. */
export function addTrotWalks(day: MockDay): SessionSummary[] {
  const total = WALKS.reduce((a, m) => a + m, 0)
  let at = FIRST_START
  let left = TROT_STEPS
  return WALKS.map((minutes, i) => {
    const steps = i === WALKS.length - 1 ? left : Math.round((TROT_STEPS * minutes) / total)
    left -= steps
    for (const [hour, n] of byHour(at, minutes, steps)) day.hours[hour].t += n
    const start = parseDayKey(day.date)
    start.setMinutes(at)
    const session: SessionSummary = {
      id: newSessionId(),
      deviceId: TROT_DEVICE.id,
      deviceName: TROT_DEVICE.name,
      startedAt: toIso(start),
      endedAt: toIso(new Date(start.getTime() + minutes * 60_000)),
      live: false,
      activeSeconds: minutes * 60,
      steps,
      distanceKm: round2((KMH * minutes) / 60),
      energyKcal: Math.round(kcalPerMinute(KMH) * minutes),
      avgSpeedKmh: KMH,
      maxSpeedKmh: KMH,
      stepsEstimated: false,
      note: null,
      walkingSeconds: minutes * 60,
      interruptions: 0,
      deviceEnergyKcal: Math.round(kcalPerMinute(KMH) * minutes),
      inclinePercent: 0,
      inclineMixed: false,
    }
    day.sessions.push(session)
    at += minutes + 6 + (i % 3) * 4
    return session
  })
}

/** Takes Trot's walks out of `day` again (the import batch removed). */
export function removeTrotWalks(day: MockDay, walks: SessionSummary[]) {
  for (const walk of walks) {
    const start = new Date(walk.startedAt)
    for (const [hour, n] of byHour(start.getHours() * 60 + start.getMinutes(), walk.activeSeconds / 60, walk.steps)) day.hours[hour].t -= n
  }
  const ids = new Set(walks.map((w) => w.id))
  day.sessions = day.sessions.filter((s) => !ids.has(s.id))
}

// A walk's steps per hour, whole steps that add up to exactly `steps`, so the day's total matches the walks.
function byHour(startMin: number, minutes: number, steps: number): Map<number, number> {
  const out = new Map<number, number>()
  let given = 0
  for (let m = 1; m <= minutes; m++) {
    const upTo = Math.round((steps * m) / minutes)
    const hour = Math.floor((startMin + m - 1) / 60)
    out.set(hour, (out.get(hour) ?? 0) + upTo - given)
    given = upTo
  }
  return out
}
