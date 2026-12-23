import { QueryClient, QueryClientProvider } from "@tanstack/react-query"
import { MotionConfig } from "motion/react"
import type { ReactNode } from "react"

import { Toaster } from "@/components/ui/sonner"
import { TooltipProvider } from "@/components/ui/tooltip"
import { ErrorSounds } from "@/lib/sound/sound-cues"

import { LiveSync } from "./live-sync"

const queryClient = new QueryClient({
  defaultOptions: {
    queries: { staleTime: 30_000, gcTime: 5 * 60_000, refetchOnWindowFocus: true, retry: 1 },
  },
})

/** What both pages (the main window and the menu bar view) run inside. */
export function Providers({ children, toasts = "bottom-right" }: { children: ReactNode; toasts?: "bottom-right" | "top-center" }) {
  return (
    <MotionConfig reducedMotion="user">
      <QueryClientProvider client={queryClient}>
        <TooltipProvider delay={400}>
          <LiveSync />
          {children}
          <Toaster position={toasts} />
          <ErrorSounds />
        </TooltipProvider>
      </QueryClientProvider>
    </MotionConfig>
  )
}
