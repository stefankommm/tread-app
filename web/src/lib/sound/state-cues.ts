import { useQuery } from "@tanstack/react-query"
import { useEffect, useRef } from "react"
import { toast } from "sonner"

import { useSettings } from "@/hooks/use-settings"
import { api } from "@/lib/api"
import { formatDuration, formatSteps } from "@/lib/format"
import { onAppAnswer, type LiveState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"

import { reportOnce } from "./engine"
import { claimed } from "./policy"
import { soundSettings } from "./settings"
import { sound } from "./sound"
import { StateCues } from "./state-machine"

/** Mounted once, in the main window only (app/app.tsx): the popover never voices state, nor shows its notices. */
export function useStateCues(live: LiveState) {
  const units = useSettings().data?.units ?? "metric"
  const stats = useQuery({ queryKey: qk.stats, queryFn: api.stats, staleTime: 5 * 60_000 }).data ?? null
  const unitsRef = useRef(units)
  const machine = useRef<StateCues | null>(null)

  useEffect(() => {
    unitsRef.current = units
  })
  useEffect(() => {
    machine.current ??= new StateCues({
      play: (name, options) => sound.play(name, { ...options, origin: "state" }),
      run: (steps) => sound.run(steps, "state"),
      now: Date.now,
      setTimeout: (fn, ms) => setTimeout(fn, ms),
      clearTimeout: (timer) => clearTimeout(timer as ReturnType<typeof setTimeout>),
      padBeeps: () => soundSettings().padBeeps,
      claimed,
      load: (key) => {
        try {
          return localStorage.getItem(key)
        } catch {
          return null
        }
      },
      store: (key, value) => {
        try {
          localStorage.setItem(key, value)
        } catch {
          // Without storage, "once a day" holds until the page reloads.
        }
      },
      units: () => unitsRef.current,
      keepAwake: sound.keepAwake,
      walkSaved: (walk) => toast(`Walk saved · ${formatSteps(walk.steps)} steps · ${formatDuration(walk.walkingSeconds)}`),
    })
  }, [])
  // Heartbeats keep a quiet but healthy stream's last state current (StateCues.heard).
  useEffect(() => onAppAnswer((at) => machine.current?.heard(at)), [])
  useEffect(() => machine.current?.setStats(stats), [stats])
  useEffect(() => {
    // Sound never takes the page down: a state the rules did not expect is silence, logged once.
    try {
      machine.current?.feed(live)
    } catch (error) {
      reportOnce(error)
    }
  }, [live])
}
