import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { toast } from "sonner"

import { api } from "@/lib/api"
import type { Settings } from "@/lib/api-types"
import type { Units } from "@/lib/format"
import { qk } from "@/lib/query-keys"

/** The app's settings (GET /api/settings). */
export function useSettings() {
  return useQuery({ queryKey: qk.settings, queryFn: api.settings, staleTime: 60_000 })
}

/** Metric until the settings say otherwise: every formatter in lib/format.ts takes it. */
export function useUnits(): Units {
  return useSettings().data?.units ?? "metric"
}

/**
 * Saves a change to the settings. Optimistic: the cache shows the change at once and goes back if the app refuses
 * it, with the app's reason as a toast. A change of goal or units shows in every day, so history is refreshed.
 *
 *   const save = useSaveSettings()
 *   save.mutate({ dailyStepGoal: 12000 })
 */
export function useSaveSettings() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (change: Partial<Settings>) => {
      const current = queryClient.getQueryData<Settings>(qk.settings) ?? (await api.settings())
      // Every save sends the whole Settings: a PUT without sessionAdvisoryMinutes would reset the break advice to 60.
      const next = { ...current, ...change }
      return api.saveSettings({ ...next, sessionAdvisoryMinutes: next.sessionAdvisoryMinutes ?? 60 })
    },
    onMutate: async (change) => {
      await queryClient.cancelQueries({ queryKey: qk.settings })
      const before = queryClient.getQueryData<Settings>(qk.settings)
      if (before) queryClient.setQueryData<Settings>(qk.settings, { ...before, ...change })
      return { before }
    },
    onError: (error, _change, context) => {
      if (context?.before) queryClient.setQueryData(qk.settings, context.before)
      toast.error(error.message)
    },
    onSuccess: (saved, change) => {
      queryClient.setQueryData(qk.settings, saved)
      if ("dailyStepGoal" in change || "mergeMode" in change || "strideLengthM" in change) void queryClient.invalidateQueries({ queryKey: qk.history })
    },
  })
}
