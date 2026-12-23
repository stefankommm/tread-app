import { useQuery } from "@tanstack/react-query"

import { api } from "@/lib/api"
import type { LiveState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"

/**
 * Trot, the other walking pad app, on this Mac (GET /api/trot). Asked on mount and every 30 s while no treadmill is
 * connected (Trot may be what holds it); never while a walk is being recorded, when Tread holds the pad itself. The
 * last answer stays readable meanwhile.
 */
export function useTrot(live: LiveState) {
  const app = live.app
  const recording = !!app?.session
  const connected = app?.connection.phase === "connected"
  return useQuery({
    queryKey: qk.trot,
    queryFn: api.trot,
    enabled: !!app && !recording,
    staleTime: 0,
    refetchInterval: connected ? false : 30_000,
  })
}
