import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { toast } from "sonner"

import { api } from "@/lib/api"
import type { DevicesResponse, SavedDevice } from "@/lib/api-types"
import { refreshAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

/**
 * GET /api/devices, polled every second while a scan runs (found treadmills appear one by one) and every 10 s
 * otherwise, so "connected" and "last connected" follow the live state.
 */
export function useDevices() {
  return useQuery({
    queryKey: qk.devices,
    queryFn: api.devices,
    refetchInterval: (query) => (query.state.data?.scanning ? 1000 : 10_000),
  })
}

type ConnectTarget = Parameters<typeof api.connect>[0]

/**
 * Everything the Devices view can ask of the app. Connecting only starts the attempt (progress shows in the live
 * state), so each action refreshes the state and the device list instead of waiting for a result. Failures show
 * the app's words as a toast.
 */
export function useDeviceActions() {
  const queryClient = useQueryClient()
  const settle = () => {
    void refreshAppState()
    void queryClient.invalidateQueries({ queryKey: qk.devices })
  }
  const onError = (error: Error) => toast.error(error.message)

  // Each action sounds at the press; the connection's own answer (link.up) follows from the live state.
  const connect = useMutation({ mutationFn: (target: ConnectTarget) => api.connect(target), onMutate: () => cue.command("connect"), onSettled: settle, onError })
  const disconnect = useMutation({ mutationFn: api.disconnect, onMutate: () => cue.command("disconnect"), onSettled: settle, onError })
  const scan = useMutation({
    mutationFn: api.scan,
    onMutate: () => cue.command("scan"),
    // Show the scan at once: the list's next poll would otherwise lag up to 10 s behind the button.
    onSuccess: () => queryClient.setQueryData<DevicesResponse>(qk.devices, (d) => d && { ...d, scanning: true, found: [] }),
    onSettled: () => void queryClient.invalidateQueries({ queryKey: qk.devices }),
    onError,
  })

  // Rename and the auto-connect switch show at once and go back if the app refuses.
  const update = useMutation({
    mutationFn: ({ id, change }: { id: number; change: { name?: string; autoConnect?: boolean } }) => api.updateDevice(id, change),
    onMutate: async ({ id, change }) => {
      if (change.autoConnect !== undefined) cue.toggle(change.autoConnect)
      else cue.done()
      await queryClient.cancelQueries({ queryKey: qk.devices })
      const before = queryClient.getQueryData<DevicesResponse>(qk.devices)
      if (before) queryClient.setQueryData<DevicesResponse>(qk.devices, { ...before, saved: before.saved.map((s) => (s.id === id ? { ...s, ...change } : s)) })
      return { before }
    },
    onError: (error, _vars, context) => {
      if (context?.before) queryClient.setQueryData(qk.devices, context.before)
      toast.error(error.message)
    },
    onSuccess: (saved: SavedDevice) =>
      queryClient.setQueryData<DevicesResponse>(qk.devices, (d) => d && { ...d, saved: d.saved.map((s) => (s.id === saved.id ? { ...s, ...saved } : s)) }),
    onSettled: settle,
  })

  const forget = useMutation({
    mutationFn: (device: SavedDevice) => api.forgetDevice(device.id),
    // Forgetting the connected one lets the link go too.
    onMutate: (device) => {
      if (device.connected) cue.command("disconnect")
    },
    onSuccess: (_none, device) => {
      if (!device.connected) cue.toggle(false)
      queryClient.setQueryData<DevicesResponse>(qk.devices, (d) => d && { ...d, saved: d.saved.filter((s) => s.id !== device.id) })
      toast.success(`Forgot ${device.name}. Its walks stay in your history.`)
    },
    onSettled: settle,
    onError,
  })

  return { connect, disconnect, scan, update, forget }
}

export type DeviceActions = ReturnType<typeof useDeviceActions>
