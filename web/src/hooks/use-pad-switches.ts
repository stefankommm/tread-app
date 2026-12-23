import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { toast } from "sonner"

import { api } from "@/lib/api"
import type { SwitchesResponse, SwitchId, TreadmillSwitchState } from "@/lib/api-types"
import type { LiveState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"
import { saveSoundSettings, soundSettings } from "@/lib/sound/settings"

export const SWITCH_WORDS: Record<SwitchId, { label: string; description: string }> = {
  beep: { label: "Beep", description: "The treadmill beeps when you press its buttons and counts 3-2-1 before the belt moves." },
  autoPause: { label: "Auto-pause", description: "The belt pauses a few seconds after you step off." },
}

export interface PadSwitch extends TreadmillSwitchState {
  /** Why it cannot be changed now, in words; null when it can. */
  reason: string | null
}

const WARNED_KEY = "tread-beep-off-warned"
// The switches each pad has answered about before, so an unavailable one reads as "not now" rather than "never".
const SEEN_KEY = "tread-switches-seen"

function load(key: string): string | null {
  try {
    return localStorage.getItem(key)
  } catch {
    return null
  }
}

function store(key: string, value: string) {
  try {
    localStorage.setItem(key, value)
  } catch {
    // Without storage this holds until the page reloads (the warning may come once more, a reason may read "never").
  }
}

function seenBefore(deviceId: number): Set<string> {
  try {
    return new Set(JSON.parse(load(SEEN_KEY) ?? "{}")[deviceId] ?? [])
  } catch {
    return new Set()
  }
}

function rememberSeen(deviceId: number, switches: TreadmillSwitchState[]) {
  const seen = seenBefore(deviceId)
  const before = seen.size
  for (const s of switches) if (s.available) seen.add(s.id)
  if (seen.size === before) return
  let all: Record<string, string[]> = {}
  try {
    all = JSON.parse(load(SEEN_KEY) ?? "{}")
  } catch {
    // A broken entry is replaced.
  }
  store(SEEN_KEY, JSON.stringify({ ...all, [deviceId]: [...seen] }))
}

/**
 * The connected treadmill's own switches (GET /api/treadmill/switches; they are not in the live state, so they are
 * polled while connected), and turning one on or off: shown at once, put back with the app's reason if the pad
 * refuses. Null while nothing is connected; `switches` null until the first answer.
 */
export function usePadSwitches(live: LiveState) {
  const queryClient = useQueryClient()
  const app = live.app
  const device = app?.connection.phase === "connected" ? app.connection.device : null
  const belt = app?.telemetry?.state
  const moving = belt === "starting" || belt === "running" || belt === "stopping"
  const query = useQuery({
    queryKey: qk.switches,
    queryFn: async () => {
      const answer = await api.switches()
      if (device) rememberSeen(device.id, answer.switches)
      return answer
    },
    enabled: !!device,
    refetchInterval: 15_000,
  })

  const change = useMutation({
    mutationFn: ({ id, on }: { id: SwitchId; on: boolean }) => api.setSwitch(id, on),
    onMutate: async ({ id, on }) => {
      cue.toggle(on)
      await queryClient.cancelQueries({ queryKey: qk.switches })
      const before = queryClient.getQueryData<SwitchesResponse>(qk.switches)
      if (before) queryClient.setQueryData<SwitchesResponse>(qk.switches, { switches: before.switches.map((s) => (s.id === id ? { ...s, on } : s)) })
      return { before }
    },
    onError: (error, _vars, context) => {
      if (context?.before) queryClient.setQueryData(qk.switches, context.before)
      toast.error(error.message)
    },
    onSuccess: (answer, { id, on }) => {
      queryClient.setQueryData(qk.switches, answer)
      if (id === "beep" && !on) warnSilentCountdown()
    },
  })

  if (!device) return null
  const seen = seenBefore(device.id)
  const switches: PadSwitch[] | null = query.data?.switches.map((s) => ({
    ...s,
    // Some pads answer about a switch only while the belt is still: one seen before, or asked about while the belt
    // moves, is "not now"; one never seen is not on this pad. A stale pad keeps its switches: the link is still up.
    reason: s.available
      ? live.offline
        ? "Tread is not answering right now"
        : null
      : seen.has(s.id) || moving
        ? "Not available right now"
        : "Not supported by this treadmill",
  })) ?? null
  return { switches, set: (id: SwitchId, on: boolean) => change.mutate({ id, on }) }
}

/** Once: muting the pad's beeps also silences its countdown, and Tread can count down in its place. */
function warnSilentCountdown() {
  if (load(WARNED_KEY)) return
  store(WARNED_KEY, "1")
  const tread = soundSettings()
  toast("The 3-2-1 before the belt moves will be silent too", {
    description: tread.padBeeps && tread.level !== "off" ? "Tread can count down instead." : undefined,
    action: tread.padBeeps && tread.level !== "off" ? { label: "Let Tread count", onClick: () => saveSoundSettings({ padBeeps: false }) } : undefined,
    duration: 10_000,
  })
}
