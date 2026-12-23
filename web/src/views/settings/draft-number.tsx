import { useEffect, useRef, useState, type ComponentProps } from "react"

import { NumberField } from "@/components/ui/number-field"
import { cue } from "@/lib/sound/cues"

/**
 * A NumberField that saves by itself: each change waits 600 ms for the next keystroke or click, and only a value
 * inside min..max is sent, so typing "12000" does not save 1, 12 and 120 on the way. Until then it shows what is
 * typed; afterwards it shows `value` again (which the optimistic save has already moved).
 */
export function DraftNumberField({
  value,
  onCommit,
  min,
  max,
  ...props
}: Omit<ComponentProps<typeof NumberField>, "value" | "onValueChange" | "defaultValue"> & {
  value: number | null
  onCommit: (value: number) => void
  min: number
  max: number
}) {
  const [draft, setDraft] = useState<number | null>(null)
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined)
  useEffect(() => () => clearTimeout(timer.current), [])

  const change = (next: number | null) => {
    setDraft(next)
    clearTimeout(timer.current)
    if (next === null || next < min || next > max) return
    timer.current = setTimeout(() => {
      setDraft(null)
      if (next === value) return
      onCommit(next)
      cue.done()
    }, 600)
  }

  return <NumberField {...props} min={min} max={max} value={draft ?? value} onValueChange={change} />
}
