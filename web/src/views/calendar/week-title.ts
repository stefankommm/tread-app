import { parseDayKey } from "@/lib/dates"
import { formatDayShort } from "@/lib/format"

/** A week as a title: "Nov 23 – 29, 2026", "Nov 30 – Dec 6, 2026", "Dec 28, 2026 – Jan 3, 2027". */
export function weekTitle(week: string[]): string {
  const first = week[0]
  const last = week[week.length - 1]
  const year = (d: string) => parseDayKey(d).getFullYear()
  if (year(first) !== year(last)) return `${formatDayShort(first)}, ${year(first)} – ${formatDayShort(last)}, ${year(last)}`
  const end = first.slice(0, 7) === last.slice(0, 7) ? String(Number(last.slice(8))) : formatDayShort(last)
  return `${formatDayShort(first)} – ${end}, ${year(last)}`
}
