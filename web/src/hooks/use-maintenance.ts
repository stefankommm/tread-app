import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { useEffect, useSyncExternalStore } from "react"
import { toast } from "sonner"

import { api } from "@/lib/api"
import type { AppState, MaintenanceEntry, MaintenanceEntryInput, MaintenanceResponse } from "@/lib/api-types"
import { refreshAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"
import { formatDayShort } from "@/lib/format"

/**
 * GET /api/devices/{id}/maintenance: the odometer, the reminders and the log. Asked again every 10 s while this
 * treadmill's belt moves (the odometer grows with the walk), every minute otherwise.
 */
export function useMaintenance(deviceId: number | null, moving = false) {
  return useQuery({
    queryKey: qk.maintenance(deviceId ?? -1),
    queryFn: () => api.maintenance(deviceId!),
    enabled: deviceId !== null,
    refetchInterval: moving ? 10_000 : 60_000,
  })
}

/** What an entry was, to put it back after a delete or an undo. */
function inputOf(entry: MaintenanceEntry): MaintenanceEntryInput {
  return { kind: entry.kind, date: entry.date, atKm: entry.atKm, atBeltHours: entry.atBeltHours, amountMl: entry.amountMl, note: entry.note }
}

/**
 * Everything the Care card can change. Each change refreshes the card and the live state (Today's reminder line
 * reads AppState.maintenance), sounds as its neighbours do (done for a save, toggle off for a removal), and shows the
 * app's words when it refuses. Logging a lubrication and removing an entry each offer Undo.
 */
export function useMaintenanceActions(deviceId: number) {
  const queryClient = useQueryClient()
  const key = qk.maintenance(deviceId)
  const settle = () => {
    void queryClient.invalidateQueries({ queryKey: key })
    void refreshAppState()
  }
  const onError = (error: Error) => toast.error(error.message)

  const remove = useMutation({
    mutationFn: (entry: MaintenanceEntry) => api.deleteMaintenanceEntry(deviceId, entry.id),
    onSuccess: (_none, entry) => {
      cue.toggle(false)
      queryClient.setQueryData<MaintenanceResponse>(key, (m) => m && { ...m, log: m.log.filter((e) => e.id !== entry.id) })
      toast.success(`Removed the entry of ${formatDayShort(entry.date)}`, {
        action: { label: "Undo", onClick: () => add.mutate({ entry: inputOf(entry), quiet: true }) },
      })
    },
    onSettled: settle,
    onError,
  })

  const add = useMutation({
    mutationFn: ({ entry }: { entry: MaintenanceEntryInput; quiet?: boolean; undoable?: boolean }) => api.addMaintenanceEntry(deviceId, entry),
    onSuccess: (saved, { quiet, undoable }) => {
      cue.done()
      queryClient.setQueryData<MaintenanceResponse>(key, (m) => m && { ...m, log: [saved, ...m.log.filter((e) => e.id !== saved.id)] })
      if (quiet) return
      if (undoable) toast.success("Lubrication logged for today", { action: { label: "Undo", onClick: () => remove.mutate(saved) } })
      else toast.success("Added to the log")
    },
    onSettled: settle,
    onError,
  })

  const update = useMutation({
    mutationFn: ({ id, change }: { id: number; change: Partial<MaintenanceEntryInput> }) => api.updateMaintenanceEntry(deviceId, id, change),
    onSuccess: (saved) => {
      cue.done()
      queryClient.setQueryData<MaintenanceResponse>(key, (m) => m && { ...m, log: m.log.map((e) => (e.id === saved.id ? saved : e)) })
    },
    onSettled: settle,
    onError,
  })

  const odometer = useMutation({
    mutationFn: (beforeTread: { beltHours: number | null; km: number | null }) => api.setOdometer(deviceId, beforeTread),
    onSuccess: (saved) => {
      cue.done()
      queryClient.setQueryData(key, saved)
    },
    onSettled: settle,
    onError,
  })

  return {
    /** "I lubricated it": today, with the odometer of today, one click; Undo in the toast. */
    lubricated: () => add.mutate({ entry: { kind: "lubrication" }, undoable: true }),
    add,
    update,
    remove,
    odometer,
  }
}

export type MaintenanceActions = ReturnType<typeof useMaintenanceActions>

// ---- the reminders on Today and in the menu bar ------------------------------------------------------------------

export type ReminderKind = "lubrication" | "warranty"

export interface Reminder {
  kind: ReminderKind
  /** One short line. */
  text: string
  /** Hides it until the state changes. */
  dismiss: () => void
}

const STORE_KEY = "tread-reminders-dismissed"
const listeners = new Set<() => void>()

function readDismissed(): string[] {
  try {
    const raw = localStorage.getItem(STORE_KEY)
    const parsed: unknown = raw ? JSON.parse(raw) : []
    return Array.isArray(parsed) ? parsed.filter((v): v is string => typeof v === "string") : []
  } catch {
    return []
  }
}

let dismissed = readDismissed()
let snapshot = dismissed.join("\n")

function writeDismissed(next: string[]) {
  dismissed = next
  snapshot = next.join("\n")
  try {
    localStorage.setItem(STORE_KEY, JSON.stringify(next))
  } catch {
    // No storage (a private window): it stays dismissed until the page reloads.
  }
  for (const l of listeners) l()
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  // The menu bar page and the main window share the storage: a dismissal in one shows in the other.
  const onStorage = (event: StorageEvent) => {
    if (event.key !== STORE_KEY) return
    dismissed = readDismissed()
    snapshot = dismissed.join("\n")
    listener()
  }
  window.addEventListener("storage", onStorage)
  return () => {
    listeners.delete(listener)
    window.removeEventListener("storage", onStorage)
  }
}

/** Keys that name a reminder in one state: a new state (due → overdue, a new warranty window) shows it again. */
const lubricationKey = (deviceId: number, state: string) => `${deviceId}:lubrication:${state}`
const warrantyKey = (deviceId: number) => `${deviceId}:warranty`

/**
 * The one reminder worth a quiet line on Today and a mark in the menu bar, or null: lubrication due or overdue first,
 * then the warranty in its last months. "soon" is never one (it shows on the Care card only). Each can be dismissed
 * until its state changes; the dismissals are this Mac's own (localStorage).
 */
export function useReminder(app: AppState | null): Reminder | null {
  const seen = useSyncExternalStore(subscribe, () => snapshot)
  const m = app?.maintenance ?? null
  const state = m?.lubrication.state

  // Once lubrication is no longer due (it was done), a later "due" is a new reminder: forget the old dismissals.
  useEffect(() => {
    if (!m || state === "due" || state === "overdue") return
    const prefix = `${m.deviceId}:lubrication:`
    if (dismissed.some((k) => k.startsWith(prefix))) writeDismissed(dismissed.filter((k) => !k.startsWith(prefix)))
  }, [m, state])

  if (!m) return null
  const isSeen = (key: string) => seen.split("\n").includes(key)
  const dismissKey = (key: string) => () => {
    cue.toggle(false)
    writeDismissed([...dismissed.filter((k) => k !== key), key])
  }

  if ((state === "due" || state === "overdue") && !isSeen(lubricationKey(m.deviceId, state))) {
    return {
      kind: "lubrication",
      text: state === "overdue" ? "The belt is overdue for lubrication" : "Time to lubricate the belt",
      dismiss: dismissKey(lubricationKey(m.deviceId, state)),
    }
  }
  if (m.warrantyReminder && !isSeen(warrantyKey(m.deviceId))) {
    return { kind: "warranty", text: "The warranty ends soon: report faults now", dismiss: dismissKey(warrantyKey(m.deviceId)) }
  }
  return null
}

// ---- opening the Care card from a reminder -----------------------------------------------------------------------

let careWanted = false

/** Asks the Devices view to bring the Care card into view when it next shows it. */
export function wantCareCard() {
  careWanted = true
}

/** True once after wantCareCard(). */
export function takeCareWanted(): boolean {
  const was = careWanted
  careWanted = false
  return was
}
