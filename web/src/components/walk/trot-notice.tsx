import { ChevronRight, Info } from "lucide-react"
import { AnimatePresence, motion } from "motion/react"

import { Callout } from "@/components/ui/callout"
import { Collapsible, CollapsiblePanel, CollapsibleTrigger } from "@/components/ui/collapsible"
import type { TrotStatus } from "@/lib/api-types"
import { CopyButton } from "@/views/settings/copy-button"

const STOP_COMMAND = 'pkill -TERM -f "trot daemon"'

/**
 * A calm word while Trot, another app for this walking pad, runs on this Mac: a pad talks to one app at a time, so
 * Trot may be why Tread cannot connect. With how to stop Trot, folded. It slides open and shut rather than
 * appearing, so what is under it moves deliberately, not with a jump. `className` spaces it from what is above
 * (as padding, so the space opens and closes with it).
 */
export function TrotNotice({ trot, className }: { trot: TrotStatus | undefined; className?: string }) {
  const show = !!trot?.detected && trot.running
  return (
    <AnimatePresence initial={false}>
      {show && (
        <motion.div
          key="trot"
          className="w-full overflow-hidden"
          initial={{ height: 0, opacity: 0 }}
          animate={{ height: "auto", opacity: 1 }}
          exit={{ height: 0, opacity: 0 }}
          transition={{ duration: 0.25, ease: [0.32, 0.72, 0, 1] }}
        >
          <div className={className}>
            <Callout tone="info" icon={<Info />} className="text-left">
              <p>Trot is running on this Mac and may be holding your treadmill. A treadmill talks to one app at a time.</p>
              <Collapsible>
                <CollapsibleTrigger className="group -ml-1 mt-1 flex items-center gap-1 rounded-sm px-1 text-ui text-muted-foreground outline-none hover:text-foreground focus-ring">
                  How to stop Trot
                  <ChevronRight aria-hidden className="size-3.5 transition-transform duration-200 group-data-[panel-open]:rotate-90 motion-reduce:transition-none" />
                </CollapsibleTrigger>
                <CollapsiblePanel>
                  <div className="grid gap-2 pt-1.5 text-ui text-muted-foreground">
                    <p>Quit Trot Panel (closing it stops Trot too), or run this in Terminal:</p>
                    <div className="flex min-w-0 items-center gap-1 rounded-md border bg-background py-0.5 pr-0.5 pl-2.5">
                      <code className="min-w-0 flex-1 truncate font-sans text-ui text-foreground tabular-nums select-all" title={STOP_COMMAND}>
                        {STOP_COMMAND}
                      </code>
                      <CopyButton value={STOP_COMMAND} label="Copy the command" />
                    </div>
                    <p>Trot lets go of the treadmill when it stops. Its history is not touched.</p>
                  </div>
                </CollapsiblePanel>
              </Collapsible>
            </Callout>
          </div>
        </motion.div>
      )}
    </AnimatePresence>
  )
}
