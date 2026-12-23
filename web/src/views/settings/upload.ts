import { accessHeaders, ApiError, problemOf } from "@/lib/api"
import type { ImportBatch } from "@/lib/api-types"

/**
 * POST /api/import/apple-health with upload progress. api.importAppleHealth sends the same request with fetch,
 * which cannot report how much of a 100 MB export has gone up; XMLHttpRequest can. `onSent` is called once every
 * byte is up: from then on the app is reading the export, which takes longer than the upload itself.
 */
export function uploadAppleHealth(file: File, onProgress: (share: number) => void, onSent: () => void): Promise<ImportBatch> {
  return new Promise((resolve, reject) => {
    const xhr = new XMLHttpRequest()
    xhr.open("POST", "/api/import/apple-health")
    for (const [name, value] of Object.entries(accessHeaders())) xhr.setRequestHeader(name, value)
    // Years of Health data take minutes to read (api.ts gives the fetch version the same 10 minutes).
    xhr.timeout = 600_000
    xhr.upload.onprogress = (event) => event.lengthComputable && onProgress(event.loaded / event.total)
    xhr.upload.onload = onSent
    xhr.onload = async () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        try {
          resolve(JSON.parse(xhr.responseText) as ImportBatch)
        } catch {
          reject(new ApiError(xhr.status, "Tread's answer could not be read."))
        }
        return
      }
      reject(await problemOf(new Response(xhr.responseText, { status: xhr.status, headers: { "Content-Type": "application/json" } })))
    }
    xhr.onerror = () => reject(new ApiError(0, "Tread did not answer. Is it still running?"))
    xhr.ontimeout = () => reject(new ApiError(0, "Reading the export took longer than 10 minutes, so Tread gave up waiting."))
    const form = new FormData()
    form.append("file", file)
    xhr.send(form)
  })
}
