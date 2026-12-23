import { Check, Copy } from "lucide-react"
import { useRef, useState } from "react"
import { toast } from "sonner"

import { Button } from "@/components/ui/button"
import { cue } from "@/lib/sound/cues"

/** Puts text on the clipboard. The async API needs a secure context (127.0.0.1 is one); the fallback covers the rest. */
async function copyText(text: string): Promise<void> {
  if (navigator.clipboard) return navigator.clipboard.writeText(text)
  const area = document.createElement("textarea")
  area.value = text
  area.style.position = "fixed"
  area.style.opacity = "0"
  document.body.append(area)
  area.select()
  const done = document.execCommand("copy")
  area.remove()
  if (!done) throw new Error("The clipboard is not available.")
}

/**
 * A small button that copies `value` and turns into a check for a moment. `label` names what it copies
 * ("Copy the address"); it is the button's accessible name and, with `showLabel`, its visible words too.
 */
export function CopyButton({ value, label, showLabel = false, disabled }: { value: string; label: string; showLabel?: boolean; disabled?: boolean }) {
  const [copied, setCopied] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined)

  const copy = async () => {
    try {
      await copyText(value)
      cue.tick()
      setCopied(true)
      clearTimeout(timer.current)
      timer.current = setTimeout(() => setCopied(false), 1500)
    } catch (error) {
      toast.error(error instanceof Error ? error.message : "Could not copy.")
    }
  }

  const icon = copied ? <Check className="text-goal" aria-hidden /> : <Copy aria-hidden />
  return showLabel ? (
    <Button variant="outline" size="sm" onClick={() => void copy()} disabled={disabled}>
      {icon}
      {copied ? "Copied" : label}
    </Button>
  ) : (
    <Button variant="ghost" size="icon-sm" aria-label={copied ? "Copied" : label} title={label} onClick={() => void copy()} disabled={disabled}>
      {icon}
    </Button>
  )
}
