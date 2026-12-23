import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { useState } from "react"
import { toast } from "sonner"

import { accessHeaders, api, ApiError, problemOf } from "@/lib/api"
import type { DevicePhoto, DeviceProfile, DeviceProfileUpdate, InclineInfo } from "@/lib/api-types"
import { refreshAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"
import { sound } from "@/lib/sound/sound"

/** GET /api/devices/{id}/profile; null id asks nothing. */
export function useDeviceProfile(deviceId: number | null) {
  return useQuery({
    queryKey: qk.profile(deviceId ?? -1),
    queryFn: () => api.profile(deviceId!),
    enabled: deviceId !== null,
    staleTime: 30_000,
  })
}

/** After a profile, photo or incline change: the profile, the device list and the live state show it. */
async function refreshAll(queryClient: ReturnType<typeof useQueryClient>, deviceId: number) {
  await Promise.all([
    refreshAppState(),
    queryClient.invalidateQueries({ queryKey: qk.devices }),
    queryClient.invalidateQueries({ queryKey: qk.profile(deviceId) }),
  ])
}

/** PUT /api/devices/{id}/profile. The caller shows the app's refusal next to the form; success sounds `done`. */
export function useSaveProfile(deviceId: number) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (change: DeviceProfileUpdate) => api.saveProfile(deviceId, change),
    onSuccess: async (profile: DeviceProfile) => {
      cue.done()
      queryClient.setQueryData(qk.profile(deviceId), profile)
      await refreshAll(queryClient, deviceId)
    },
  })
}

/**
 * The manual incline of a device: whether it is on (shown at once when flipped, kept until the live state and the
 * device list say the same), and flipping it (PUT …/incline). A refusal (409: the profile has no manual incline of a
 * known height) puts it back and says why. Sounds like the other switches.
 */
export function useIncline(deviceId: number | null, info: InclineInfo | null | undefined) {
  const queryClient = useQueryClient()
  const change = useMutation({
    mutationKey: ["incline", deviceId],
    mutationFn: async (on: boolean) => {
      const answer = await api.setIncline(deviceId!, on)
      // Pending until everything that shows the incline has the new value, so the switch never flickers back.
      queryClient.setQueryData<DeviceProfile>(qk.profile(deviceId!), (p) => p && { ...p, incline: answer })
      await refreshAll(queryClient, deviceId!)
      return answer
    },
    onMutate: (on) => cue.toggle(on),
    onError: (error) => toast.error(error.message),
  })
  const on = change.isPending ? change.variables : (info?.on ?? false)
  return { on, pending: change.isPending, set: (next: boolean) => deviceId !== null && change.mutate(next) }
}

// One object URL per photo Blob, made once and kept: a photo changes rarely, and revoking it in an effect would
// break the image under StrictMode's second mount.
const urls = new WeakMap<Blob, string>()
function objectUrl(blob: Blob): string {
  let url = urls.get(blob)
  if (!url) {
    url = URL.createObjectURL(blob)
    urls.set(blob, url)
  }
  return url
}

/**
 * The device's photo as a blob URL (GET …/photo needs the access header, which an <img src> cannot send), fetched
 * again only when its version changes. `url` null while there is none or it loads.
 */
export function usePhotoUrl(deviceId: number, version: string | null) {
  const query = useQuery({
    queryKey: qk.photo(deviceId, version ?? ""),
    queryFn: () => api.photo(deviceId),
    enabled: version !== null,
    staleTime: Infinity,
    gcTime: 15 * 60_000,
    retry: 1,
  })
  return { url: version && query.data ? objectUrl(query.data) : null, loading: version !== null && query.isPending, failed: query.isError }
}

/** PUT …/photo with upload progress (fetch cannot report it), as multipart "file". */
function uploadPhoto(deviceId: number, file: Blob, onProgress: (share: number) => void): Promise<DevicePhoto> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest()
    xhr.open("PUT", `/api/devices/${deviceId}/photo`)
    for (const [name, value] of Object.entries(accessHeaders())) xhr.setRequestHeader(name, value)
    xhr.timeout = 120_000
    xhr.upload.onprogress = (event) => event.lengthComputable && onProgress(event.loaded / event.total)
    xhr.onload = async () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        try {
          resolve(JSON.parse(xhr.responseText) as DevicePhoto)
        } catch {
          reject(new ApiError(xhr.status, "Tread's answer could not be read."))
        }
        return
      }
      reject(await problemOf(new Response(xhr.responseText, { status: xhr.status, headers: { "Content-Type": "application/json" } })))
    }
    xhr.onerror = () => reject(new ApiError(0, "Tread did not answer. Is it still running?"))
    xhr.ontimeout = () => reject(new ApiError(0, "Sending the photo took too long, so Tread gave up waiting."))
    const form = new FormData()
    form.append("file", file, file instanceof File ? file.name : "photo")
    xhr.send(form)
  })
}

export interface PhotoActions {
  /** 0–1 while a photo goes up; null otherwise. */
  progress: number | null
  /** The app's words for the last failure; null when there is none. */
  error: string | null
  removing: boolean
  upload: (file: Blob) => void
  /** Removes the photo; the toast offers to put it back. */
  remove: () => void
  dismissError: () => void
}

/**
 * Adding, replacing and removing a device's photo. The new photo shows at once from the file itself (no second
 * download); a removed one can be put back from the toast while its bytes are still at hand.
 */
export function usePhotoActions(deviceId: number, version: string | null): PhotoActions {
  const queryClient = useQueryClient()
  const [progress, setProgress] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [removing, setRemoving] = useState(false)

  const upload = (file: Blob) => {
    setError(null)
    setProgress(0)
    uploadPhoto(deviceId, file, setProgress)
      .then(async (photo) => {
        queryClient.setQueryData(qk.photo(deviceId, photo.version), file)
        cue.done()
        await refreshAll(queryClient, deviceId)
      })
      .catch((e: Error) => {
        // As a refused Apple Health import sounds.
        sound.play("nope")
        setError(e.message)
      })
      .finally(() => setProgress(null))
  }

  const remove = () => {
    const kept = version ? queryClient.getQueryData<Blob>(qk.photo(deviceId, version)) : undefined
    setError(null)
    setRemoving(true)
    api
      .deletePhoto(deviceId)
      .then(async () => {
        cue.toggle(false)
        await refreshAll(queryClient, deviceId)
        toast("Photo removed", kept ? { action: { label: "Undo", onClick: () => upload(kept) } } : undefined)
      })
      .catch((e: Error) => setError(e.message))
      .finally(() => setRemoving(false))
  }

  return { progress, error, removing, upload, remove, dismissError: () => setError(null) }
}
