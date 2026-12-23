import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { plural } from "@/lib/format"
import { cn } from "@/lib/utils"

/**
 * "Reconnected 2×", quiet, with a tip saying nothing was lost. Renders a span, so it can sit inside a row's button.
 * Nothing for a walk the link held through.
 */
export function ReconnectedNote({ count, className }: { count: number; className?: string }) {
  if (count <= 0) return null
  return (
    <Tooltip>
      <TooltipTrigger render={<span className={cn("cursor-default text-ui text-muted-foreground tabular-nums", className)} />}>Reconnected {count}×</TooltipTrigger>
      <TooltipContent className="max-w-64 text-ui">
        The link to the treadmill dropped {plural(count, "time")} during this walk and came back. Nothing was lost: the treadmill kept counting and Tread caught up.
      </TooltipContent>
    </Tooltip>
  )
}
