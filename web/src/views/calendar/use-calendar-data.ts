import { keepPreviousData, useQueries, useQuery, useQueryClient } from "@tanstack/react-query"
import { useEffect } from "react"

import { api } from "@/lib/api"
import type { DayDetailResponse, DaySummary } from "@/lib/api-types"
import { useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"

/**
 * The days from `from` to `to` as summaries, keyed by day. Days after today are not asked for (they have nothing).
 * Paging keeps the last answer on screen (`placeholder`) until the new one lands, so the grid dims instead of
 * flashing empty. Today comes from the live state, so its steps keep counting without a refetch.
 */
export function useDaySummaries(from: string, to: string, today: string) {
  const last = to > today ? today : to
  const live = useAppState().app?.today ?? null
  const query = useQuery({
    queryKey: qk.days(from, last),
    queryFn: () => api.days(from, last),
    enabled: from <= today,
    placeholderData: keepPreviousData,
    refetchInterval: 60_000,
  })
  const byDay = new Map<string, DaySummary>()
  if (!query.isPlaceholderData) for (const d of query.data?.days ?? []) byDay.set(d.date, d)
  if (live && live.date >= from && live.date <= last) byDay.set(live.date, live)
  return {
    byDay,
    /** Nothing to show yet: the first answer is on its way. */
    loading: from <= today && !query.data,
    /** The old period is still on screen while the new one loads. */
    placeholder: query.isPlaceholderData,
    error: query.error,
  }
}

/**
 * When the browser is idle, fetches the summaries of the periods either side of the one on screen, so paging lands
 * on data that is already there. Ranges after today are skipped.
 */
export function usePrefetchRanges(ranges: { from: string; to: string }[], today: string) {
  const queryClient = useQueryClient()
  const key = ranges.map((r) => `${r.from}:${r.to}`).join(",")
  useEffect(() => {
    const idle = window.requestIdleCallback ?? ((cb: () => void) => window.setTimeout(cb, 300))
    const cancel = window.cancelIdleCallback ?? window.clearTimeout
    const handle = idle(() => {
      for (const part of key.split(",")) {
        const [from, to] = part.split(":")
        if (from > today) continue
        const last = to > today ? today : to
        void queryClient.prefetchQuery({ queryKey: qk.days(from, last), queryFn: () => api.days(from, last) })
      }
    })
    return () => cancel(handle)
  }, [key, today, queryClient])
}

/**
 * The full answer (hours, walks, entries) for each of `days`, keyed by day. Days missing from the map are still
 * loading. GET /api/days gives no hours, so the month grid's hour strips need one request per day with steps; they
 * are small, local and cached for five minutes.
 */
export function useDayDetails(days: string[], { live }: { live?: string } = {}): Map<string, DayDetailResponse> {
  return useQueries({
    queries: days.map((day) => ({
      queryKey: qk.day(day),
      queryFn: () => api.day(day),
      staleTime: day === live ? 10_000 : 5 * 60_000,
      refetchInterval: day === live ? 15_000 : (false as const),
    })),
    combine: (results) => {
      const out = new Map<string, DayDetailResponse>()
      results.forEach((r, i) => r.data && out.set(days[i], r.data))
      return out
    },
  })
}
