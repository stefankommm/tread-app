// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { Children, isValidElement, type ComponentProps, type MouseEvent } from "react"
import { Input as InputPrimitive } from "@base-ui/react/input"
import { AlertTriangle } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * A field with things inside its box: an icon, a unit, a clear X, a footer
 * (shadcn input-group on Siteplane's geometry). The group is the field: it
 * carries the sunk surface, the focus and invalid rims of its control.
 *
 *   <InputGroup>
 *     <InputGroupAddon><Search /></InputGroupAddon>
 *     <InputGroupInput value={q} onChange={…} placeholder={t`Search…`} />
 *     <InputGroupAddon align="inline-end">
 *       <InputGroupButton aria-label={t`Clear search`} onClick={clear}><X /></InputGroupButton>
 *     </InputGroupAddon>
 *   </InputGroup>
 *
 *   <InputGroup><InputGroupInput inputMode="decimal" … /><InputGroupAddon align="inline-end"><InputGroupText>€</InputGroupText></InputGroupAddon></InputGroup>
 *
 * - InputGroup({ variant?: "default" | "soft", ...div props }): 40px on
 *   phones, 32px from sm; grows with a textarea or a block addon. Clicking a
 *   part that isn't interactive focuses the control. data-disabled while its
 *   control is disabled (field-surface dims it).
 * - InputGroupAddon({ align?: "inline-start" (default) | "inline-end" |
 *   "block-start" | "block-end", divider?: boolean }): ordered by `align`
 *   whatever the JSX order; `divider` draws a hairline between a block addon
 *   and the control.
 * - InputGroupText: muted inline text or icon (a unit, a prefix).
 * - InputGroupInput / InputGroupTextarea: the control (input / textarea
 *   props). No text size of your own: 16px on touch, 14px with a mouse.
 * - InputGroupButton: the 24px field action (clear, copy, open); pass an
 *   aria-label. A press keeps focus in the field.
 * - While the control is aria-invalid, a red AlertTriangle stands after it,
 *   before the end addons; the words go under the field, in foreground.
 */
function InputGroup({ className, variant = "default", children, onMouseDown, ...props }: ComponentProps<"div"> & { variant?: "default" | "soft" }) {
  // The control's own `disabled`, read from the children while rendering.
  const disabled = Children.toArray(children).some((child) => isValidElement<{ disabled?: boolean }>(child) && child.props.disabled === true)
  return (
    <div
      role="group"
      data-slot="input-group"
      data-variant={variant}
      data-disabled={disabled || undefined}
      className={cn(
        "group/input-group relative flex h-10 w-full min-w-0 items-center rounded-md sm:h-8 has-[textarea]:h-auto has-[textarea]:flex-col has-[textarea]:items-stretch has-[>[data-align^=block]]:h-auto has-[>[data-align^=block]]:flex-col has-[>[data-align^=block]]:items-stretch",
        variant === "soft" ? "field-surface-soft" : "field-surface",
        "data-disabled:cursor-not-allowed",
        className
      )}
      onMouseDown={(event) => {
        onMouseDown?.(event)
        focusControl(event)
      }}
      {...props}
    >
      {children}
      <AlertTriangle
        aria-hidden
        className="me-2.5 hidden size-4 shrink-0 text-destructive group-has-[[aria-invalid=true]]/input-group:flex group-has-[textarea]/input-group:absolute group-has-[textarea]/input-group:end-0 group-has-[textarea]/input-group:top-2.5"
      />
    </div>
  )
}

const INTERACTIVE = "button, a, input, select, textarea, [role=button], [role=combobox], [contenteditable=true]"

/** A press on the group's padding, an icon or a unit puts the caret in the control (Siteplane). */
function focusControl(event: MouseEvent<HTMLDivElement>) {
  if (event.defaultPrevented || (event.target as HTMLElement).closest(INTERACTIVE)) return
  const control = event.currentTarget.querySelector<HTMLElement>("[data-slot=input-group-control]:not(:disabled)")
  if (!control) return
  event.preventDefault()
  control.focus()
}

function InputGroupAddon({
  className,
  align = "inline-start",
  divider = false,
  ...props
}: ComponentProps<"div"> & { align?: "inline-start" | "inline-end" | "block-start" | "block-end"; divider?: boolean }) {
  return (
    <div
      data-slot="input-group-addon"
      data-align={align}
      className={cn(
        "flex cursor-text items-center gap-2 font-normal text-muted-foreground select-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-4",
        align === "inline-start" && "order-first ps-2.5 has-[>[data-slot=input-group-button]:first-child]:ps-1.5",
        align === "inline-end" && "order-last pe-2.5 has-[>[data-slot=input-group-button]:last-child]:pe-1",
        align === "block-start" && cn("order-first w-full px-2.5 py-1.5", divider && "border-b border-border/60"),
        align === "block-end" && cn("order-last w-full px-2.5 py-1.5", divider && "border-t border-border/60"),
        className
      )}
      {...props}
    />
  )
}

function InputGroupText({ className, ...props }: ComponentProps<"span">) {
  return <span data-slot="input-group-text" className={cn("flex items-center gap-2 whitespace-nowrap text-muted-foreground", className)} {...props} />
}

// Beside a start addon the text starts 8px after it, and ends 8px before an
// end one; the group draws the box, so the control has none of its own.
const CONTROL_CLASS =
  "min-w-0 flex-1 bg-transparent px-2.5 text-base outline-none placeholder:text-muted-foreground disabled:cursor-not-allowed pointer-fine:sm:text-body group-has-[>[data-align=inline-start]]/input-group:ps-2 group-has-[>[data-align=inline-end]]/input-group:pe-2"

// The autocomplete opt-outs ui/input.tsx sets: no field here is the user's own identity.
const NO_AUTOFILL = { autoComplete: "off", "data-1p-ignore": "", "data-lpignore": "true", "data-bwignore": "", "data-form-type": "other" }

function InputGroupInput({ className, ...props }: ComponentProps<"input">) {
  return <InputPrimitive data-slot="input-group-control" {...NO_AUTOFILL} className={cn("h-full", CONTROL_CLASS, className)} {...props} />
}

function InputGroupTextarea({ className, ...props }: ComponentProps<"textarea">) {
  return (
    <textarea
      data-slot="input-group-control"
      {...NO_AUTOFILL}
      className={cn("field-sizing-content min-h-16 resize-none py-2", CONTROL_CLASS, className)}
      {...props}
    />
  )
}

/** Siteplane's field action: a 24px box with a 16px glyph, muted until pointed at, no fill. */
function InputGroupButton({ className, type = "button", onMouseDown, ...props }: ComponentProps<"button">) {
  return (
    <button
      type={type}
      data-slot="input-group-button"
      className={cn(
        "flex size-6 shrink-0 cursor-pointer items-center justify-center rounded-chip text-muted-foreground transition-colors outline-none hover:text-foreground focus-ring touch-target disabled:pointer-events-none disabled:opacity-50 [&_svg:not([class*='size-'])]:size-4",
        className
      )}
      onMouseDown={(event) => {
        // Keep focus (and the caret) in the field: Safari blurred it on press.
        event.preventDefault()
        onMouseDown?.(event)
      }}
      {...props}
    />
  )
}

export { InputGroup, InputGroupAddon, InputGroupButton, InputGroupInput, InputGroupText, InputGroupTextarea }
