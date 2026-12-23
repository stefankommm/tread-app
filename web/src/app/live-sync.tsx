import { useQueryClient } from "@tanstack/react-query"
import { useState } from "react"

import { useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"

/**
 * Keeps history queries in step with the live state: when a walk ends, or the day turns, every day, range and the
 * stats are fetched again, so the calendar and trends never show a walk as missing. Renders nothing.
 */
export function LiveSync() {
  const live = useAppState()
  const queryClient = useQueryClient()
  const sessionId = live.app?.session?.id ?? null
  const day = live.app?.today.date ?? null
  const [seen, setSeen] = useState({ sessionId, day })
  if (seen.sessionId !== sessionId || seen.day !== day) {
    const ended = seen.sessionId !== null && seen.sessionId !== sessionId
    const turned = seen.day !== null && seen.day !== day
    setSeen({ sessionId, day })
    if (ended || turned) void queryClient.invalidateQueries({ queryKey: qk.history })
  }
  return null
}
