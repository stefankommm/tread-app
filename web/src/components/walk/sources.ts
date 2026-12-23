import type { DaySummary, StepSource } from "@/lib/api-types"

/** How each step source is named and coloured. Unknown sources (the API may add some) read as "Other". */
export const SOURCES: Record<StepSource | "other", { label: string; dot: string; fill: string }> = {
  treadmill: { label: "Treadmill", dot: "bg-source-treadmill", fill: "bg-source-treadmill" },
  "apple-health": { label: "Phone", dot: "bg-source-phone", fill: "bg-source-phone" },
  manual: { label: "Added by hand", dot: "bg-source-manual", fill: "bg-source-manual" },
  other: { label: "Other", dot: "bg-muted-foreground/40", fill: "bg-muted-foreground/40" },
}

export const sourceMeta = (source: string) => SOURCES[source as StepSource] ?? SOURCES.other

/**
 * The day's merged steps split by where they came from. Merging counts a step once even when the phone was in a
 * pocket on the treadmill, so the sources' own totals can add up to more than the day: the treadmill keeps its
 * count and the phone is credited with the rest. Returns parts in a stable order, largest first after the treadmill.
 */
export function sourceSplit(day: Pick<DaySummary, "steps" | "bySource">): { source: string; steps: number }[] {
  const tread = Math.min(day.steps, day.bySource.treadmill?.steps ?? 0)
  const manual = Math.min(day.steps - tread, day.bySource.manual?.steps ?? 0)
  const parts = [{ source: "treadmill", steps: tread }]
  const others = Object.entries(day.bySource).filter(([s]) => s !== "treadmill" && s !== "manual" && s !== "apple-health")
  const phone = day.steps - tread - manual - others.reduce((a, [, t]) => a + (t?.steps ?? 0), 0)
  parts.push({ source: "apple-health", steps: Math.max(0, phone) })
  for (const [source, totals] of others) parts.push({ source, steps: totals?.steps ?? 0 })
  parts.push({ source: "manual", steps: manual })
  return parts.filter((p) => p.steps > 0)
}
