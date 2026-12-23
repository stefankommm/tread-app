import { Menu } from "@base-ui/react/menu"
import { useId } from "react"

import { DropdownMenuItemDescription, DropdownMenuLabel, menuRowClass } from "@/components/ui/dropdown-menu"
import { Switch } from "@/components/ui/switch"
import { SWITCH_WORDS, type PadSwitch } from "@/hooks/use-pad-switches"
import type { SwitchId } from "@/lib/api-types"
import { cn } from "@/lib/utils"

/**
 * The pad's own switches as rows of real switches, each with its one-line explanation, or the reason it cannot be
 * changed now (the Devices page's connected card).
 *
 *   const pad = usePadSwitches(live)
 *   {pad && <PadSwitchRows switches={pad.switches} onChange={pad.set} />}
 */
export function PadSwitchRows({ switches, onChange }: { switches: PadSwitch[]; onChange: (id: SwitchId, on: boolean) => void }) {
  return (
    <ul className="grid gap-3.5">
      {switches.map((s) => (
        <SwitchRow key={s.id} item={s} onChange={onChange} />
      ))}
    </ul>
  )
}

function SwitchRow({ item, onChange }: { item: PadSwitch; onChange: (id: SwitchId, on: boolean) => void }) {
  const id = useId()
  const words = SWITCH_WORDS[item.id]
  return (
    <li className="flex items-start justify-between gap-4">
      <div className="min-w-0">
        <label htmlFor={id} className={cn("text-body", item.reason && "text-muted-foreground")}>
          {words.label}
        </label>
        <p className="text-ui text-pretty text-muted-foreground">{item.reason ?? words.description}</p>
      </div>
      <Switch id={id} className="mt-0.5" checked={item.on} disabled={item.reason !== null} onCheckedChange={(on) => onChange(item.id, on)} />
    </li>
  )
}

/**
 * The same switches as compact menu rows, for a dropdown menu (Today's treadmill options): the label, a switch
 * drawn on the right, and the reason under the label when it cannot be changed. The menu stays open on a toggle.
 */
export function PadSwitchMenuItems({ switches, onChange }: { switches: PadSwitch[]; onChange: (id: SwitchId, on: boolean) => void }) {
  return (
    <Menu.Group>
      <DropdownMenuLabel>On the treadmill</DropdownMenuLabel>
      {switches.map((s) => (
        <Menu.CheckboxItem
          key={s.id}
          checked={s.on}
          disabled={s.reason !== null}
          closeOnClick={false}
          onCheckedChange={(on) => onChange(s.id, on)}
          className={cn(menuRowClass, "justify-between gap-4")}
        >
          <span className="flex min-w-0 flex-col">
            {SWITCH_WORDS[s.id].label}
            {s.reason && <DropdownMenuItemDescription className="max-w-52 text-caption">{s.reason}</DropdownMenuItemDescription>}
          </span>
          {/* Drawn like the Switch; the row itself is the checkbox. */}
          <span aria-hidden data-checked={s.on ? "" : undefined} className="relative inline-flex h-4.5 w-8 shrink-0 items-center rounded-full bg-input p-0.5 transition-colors data-checked:bg-primary dark:not-data-checked:bg-input/80">
            <span className={cn("block size-3.5 rounded-full bg-background shadow-sm transition-transform", s.on && "translate-x-3.5 dark:bg-white")} />
          </span>
        </Menu.CheckboxItem>
      ))}
    </Menu.Group>
  )
}
