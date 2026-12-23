/** The views' address parameters, checked when the address is read (TanStack Router validateSearch). */

export type CalendarSearch = {
  /** "YYYY-MM"; absent means the current month. */
  month?: string
  /** "YYYY-MM-DD", the day open in the day panel. */
  day?: string
  /** Absent means "month". */
  view?: "month" | "week"
}

export function validateCalendarSearch(search: Record<string, unknown>): CalendarSearch {
  const month = typeof search.month === "string" && /^\d{4}-(0[1-9]|1[0-2])$/.test(search.month) ? search.month : undefined
  const day = typeof search.day === "string" && /^\d{4}-(0[1-9]|1[0-2])-(0[1-9]|[12]\d|3[01])$/.test(search.day) ? search.day : undefined
  const view = search.view === "week" ? "week" : undefined
  return { month, day, view }
}
