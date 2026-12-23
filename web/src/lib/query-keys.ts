/**
 * TanStack Query keys, one place for all of them so an invalidation can name a whole family:
 * `invalidateQueries({ queryKey: qk.history })` refreshes every day, range, session and the stats after a walk
 * ends or an import lands.
 */
export const qk = {
  /** Everything that is history: days, ranges, sessions, stats. */
  history: ["history"] as const,
  days: (from: string, to: string) => ["history", "days", from, to] as const,
  day: (date: string) => ["history", "day", date] as const,
  session: (id: number) => ["history", "session", id] as const,
  stats: ["history", "stats"] as const,

  devices: ["devices"] as const,
  /** A treadmill's odometer, reminders and maintenance log. */
  maintenance: (deviceId: number) => ["maintenance", deviceId] as const,
  /** A treadmill's profile (product, specifications, incline). */
  profile: (deviceId: number) => ["profile", deviceId] as const,
  /** A treadmill's photo as a Blob, per photo version (DeviceProfileSummary.photoVersion). */
  photo: (deviceId: number, version: string) => ["photo", deviceId, version] as const,
  /** The connected treadmill's own switches (beep, auto-pause). */
  switches: ["switches"] as const,
  /** Trot, the other walking pad app, on this Mac. */
  trot: ["trot"] as const,
  settings: ["settings"] as const,
  sources: ["sources"] as const,
}
