// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { cn } from "@/lib/utils"

/**
 * A placeholder block in the shape of what is loading: grey, 4px corners,
 * and a light band sweeping across it (Siteplane's shimmer, not a pulse)
 * only when the user allows motion. Size it with classes; `shape="circle"`
 * rounds it fully (an avatar).
 */
function Skeleton({ className, shape = "rect", ...props }: React.ComponentProps<"div"> & { shape?: "rect" | "circle" }) {
  return (
    <div
      data-slot="skeleton"
      data-shape={shape}
      className={cn("rounded-chip bg-muted motion-safe:animate-shimmer", shape === "circle" && "rounded-full", className)}
      {...props}
    />
  )
}

export { Skeleton }
