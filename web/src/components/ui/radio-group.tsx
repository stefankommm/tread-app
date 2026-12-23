import type { ReactNode } from "react"
import { Radio } from "@base-ui/react/radio"
import { RadioGroup as RadioGroupPrimitive } from "@base-ui/react/radio-group"

import { cn } from "@/lib/utils"

/**
 * One choice of a few (shadcn's radio group on Base UI): a 16px circle with
 * the input edge, the orange primary fill and a white dot when chosen, a hit
 * area wider than the circle, focus-ring. The edge is today's Checkbox edge
 * (a darker one is an open owner question).
 *
 *   <label className="flex items-center gap-2 text-body"><RadioGroupItem value="keep" /> …</label>
 *
 * ChoiceCard is the calm card form: the whole card is the label; chosen, its
 * edge darkens and it lifts (shadow-sm), with the orange only in the dot.
 * `title` at 400, `description` muted below it, `children` under both (a
 * control that belongs to that choice); an optional `icon` sits on a
 * neutral 32px tile between the radio and the words.
 *
 *   <RadioGroup value={role} onValueChange={setRole}>
 *     <ChoiceCard value="guest" title={<Trans>Guest</Trans>} description={<Trans>Sees everything, changes nothing</Trans>} />
 *     <ChoiceCard value="manager" title={…} description={…} />
 *   </RadioGroup>
 */
function RadioGroup({ className, ...props }: RadioGroupPrimitive.Props & { className?: string }) {
  return <RadioGroupPrimitive data-slot="radio-group" className={cn("grid gap-2", className)} {...props} />
}

function RadioGroupItem({ className, ...props }: Radio.Root.Props & { className?: string }) {
  return (
    <Radio.Root
      data-slot="radio-group-item"
      className={cn(
        "relative flex size-4 shrink-0 cursor-pointer items-center justify-center rounded-full border border-input bg-card outline-none focus-ring after:absolute after:-inset-x-3 after:-inset-y-2",
        "data-checked:border-primary data-checked:bg-primary data-disabled:cursor-not-allowed data-disabled:opacity-50",
        className,
      )}
      {...props}
    >
      <Radio.Indicator className="size-1.5 rounded-full bg-primary-foreground data-unchecked:hidden" />
    </Radio.Root>
  )
}

function ChoiceCard({ value, title, description, icon, disabled, className, children }: {
  value: string
  title: ReactNode
  description?: ReactNode
  /** A glyph on a neutral tile before the words (Import's What to import). */
  icon?: ReactNode
  disabled?: boolean
  className?: string
  children?: ReactNode
}) {
  return (
    <label
      data-slot="choice-card"
      className={cn(
        "flex cursor-pointer items-start gap-3 rounded-lg border p-3 transition-colors hover:bg-foreground/[0.03] has-data-checked:border-foreground/25 has-data-checked:shadow-sm has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-ring has-data-disabled:cursor-not-allowed has-data-disabled:opacity-50",
        className,
      )}
    >
      {/* The card dims and shows the focus as a whole, not the circle again. */}
      <RadioGroupItem value={value} disabled={disabled} className="mt-0.5 [--focus-ring-color:transparent] data-disabled:opacity-100" />
      {icon && (
        <span aria-hidden className="flex size-8 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground [&_svg]:size-4">
          {icon}
        </span>
      )}
      <span className="flex min-w-0 flex-1 flex-col gap-0.5">
        <span className="text-body">{title}</span>
        {description && <span className="text-ui text-muted-foreground">{description}</span>}
        {children}
      </span>
    </label>
  )
}

export { RadioGroup, RadioGroupItem, ChoiceCard }
