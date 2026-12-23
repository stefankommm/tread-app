import { cva, type VariantProps } from "class-variance-authority"
import { AlertTriangle } from "lucide-react"

import { Separator } from "@/components/ui/separator"
import { cn } from "@/lib/utils"

/**
 * Form layout: sections of fields, and a field's label, control, help and
 * error. One field in a dialog keeps using LabeledField / FormField
 * (form-field.tsx: they carry the required/optional rule); these are for
 * settings pages and longer forms, where fields come in sections and a
 * setting sits beside its explanation.
 *
 *   <FieldSet>
 *     <FieldLegend>Calendar feed</FieldLegend>
 *     <FieldDescription>Bookings in your phone's calendar.</FieldDescription>
 *     <FieldGroup>
 *       <Field orientation="responsive">
 *         <FieldContent>
 *           <FieldLabel htmlFor="feed">Share with the team</FieldLabel>
 *           <FieldDescription>Anyone with the link sees the times.</FieldDescription>
 *         </FieldContent>
 *         <Switch id="feed" … />
 *       </Field>
 *       <FieldSeparator />
 *       <Field data-invalid={!!error}>
 *         <FieldLabel htmlFor="name">Name</FieldLabel>
 *         <Input id="name" aria-invalid={!!error} … />
 *         <FieldError errors={[error]} />
 *       </Field>
 *     </FieldGroup>
 *   </FieldSet>
 *
 * orientation: vertical (label over control, the default), horizontal
 * (label beside it: switches, checkboxes) or responsive (stacked in a narrow
 * FieldGroup, side by side from a 28rem one: a container query, so it
 * follows the column, not the window).
 *
 * Calm (round 14): FieldLabel and FieldTitle are 400 (a label is read, not a
 * title); only FieldLegend is a title (text-title, or 500 at text-body with
 * variant="label"). FieldError is the red AlertTriangle and foreground words
 * (SYSTEM.md: an error is a red mark, never red words), and it opens with a
 * short height reveal instead of jumping the layout. A FieldLabel wrapping a
 * whole Field is a choice card: checked, its edge darkens and it lifts
 * (shadow-sm), with no orange fill; FieldTitle is its first line:
 *
 *   <FieldLabel>
 *     <Field orientation="horizontal">
 *       <Checkbox … />
 *       <FieldContent>
 *         <FieldTitle>Keep the rooms</FieldTitle>
 *         <FieldDescription>…</FieldDescription>
 *       </FieldContent>
 *     </Field>
 *   </FieldLabel>
 *
 * shadcn's Base UI Field on this app's spacing unit and text scale, with
 * Siteplane's error reveal.
 */
function FieldSet({ className, ...props }: React.ComponentProps<"fieldset">) {
  return <fieldset data-slot="field-set" className={cn("flex min-w-0 flex-col gap-5", className)} {...props} />
}

function FieldLegend({ className, variant = "legend", ...props }: React.ComponentProps<"legend"> & { variant?: "legend" | "label" }) {
  return (
    <legend
      data-slot="field-legend"
      data-variant={variant}
      className={cn("mb-2.5 data-[variant=label]:text-body data-[variant=label]:font-medium data-[variant=legend]:text-title", className)}
      {...props}
    />
  )
}

function FieldGroup({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="field-group"
      className={cn("group/field-group @container/field-group flex w-full flex-col gap-5 [&>[data-slot=field-group]]:gap-3.5", className)}
      {...props}
    />
  )
}

const fieldVariants = cva("group/field flex w-full", {
  variants: {
    orientation: {
      vertical: "flex-col gap-1 [&>*]:w-full [&>.sr-only]:w-auto",
      // With a label and description beside it, a checkbox or radio drops 1px
      // to sit on the label's first line (shadcn's alignment).
      horizontal:
        "flex-row items-center gap-3 has-[>[data-slot=field-content]]:items-start [&>[data-slot=field-label]]:flex-auto has-[>[data-slot=field-content]]:[&>[role=checkbox]]:mt-px has-[>[data-slot=field-content]]:[&>[role=radio]]:mt-px",
      responsive:
        "flex-col gap-1 [&>*]:w-full [&>.sr-only]:w-auto @md/field-group:flex-row @md/field-group:items-center @md/field-group:gap-3 @md/field-group:[&>*]:w-auto @md/field-group:has-[>[data-slot=field-content]]:items-start @md/field-group:[&>[data-slot=field-label]]:flex-auto @md/field-group:has-[>[data-slot=field-content]]:[&>[role=checkbox]]:mt-px @md/field-group:has-[>[data-slot=field-content]]:[&>[role=radio]]:mt-px",
    },
  },
  defaultVariants: { orientation: "vertical" },
})

function Field({ className, orientation = "vertical", ...props }: React.ComponentProps<"div"> & VariantProps<typeof fieldVariants>) {
  return (
    <div
      role="group"
      data-slot="field"
      data-orientation={orientation}
      className={cn(fieldVariants({ orientation }), className)}
      {...props}
    />
  )
}

/** The label and description beside a control in a horizontal field. */
function FieldContent({ className, ...props }: React.ComponentProps<"div">) {
  return <div data-slot="field-content" className={cn("flex min-w-0 flex-1 flex-col gap-1 leading-snug", className)} {...props} />
}

/**
 * variant="muted": the label in muted grey, for a quiet label beside or
 * over its control (New event's «Opcia do»), instead of a muted span inside.
 */
function FieldLabel({ className, variant = "default", ...props }: React.ComponentProps<"label"> & { variant?: "default" | "muted" }) {
  return (
    <label
      data-slot="field-label"
      data-variant={variant}
      className={cn(
        "flex w-fit items-center gap-2 text-body leading-snug group-data-[disabled=true]/field:opacity-50",
        variant === "muted" && "text-muted-foreground",
        // A choice card: the label wraps a whole Field. Checked, the edge
        // darkens and the card lifts; no orange fill (round 14).
        "has-[>[data-slot=field]]:w-full has-[>[data-slot=field]]:flex-col has-[>[data-slot=field]]:rounded-md has-[>[data-slot=field]]:border *:data-[slot=field]:p-3.5",
        "has-[>[data-slot=field]]:hover:bg-foreground/[0.03] has-[>[data-slot=field]]:has-data-checked:border-foreground/25 has-[>[data-slot=field]]:has-data-checked:shadow-sm has-[>[data-slot=field]]:has-focus-visible:outline-2 has-[>[data-slot=field]]:has-focus-visible:outline-offset-2 has-[>[data-slot=field]]:has-focus-visible:outline-ring",
        className,
      )}
      {...props}
    />
  )
}

/** A choice card's title line (400), above its FieldDescription. */
function FieldTitle({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="field-title"
      className={cn("flex items-center gap-2 text-body group-data-[disabled=true]/field:opacity-50", className)}
      {...props}
    />
  )
}

function FieldDescription({ className, ...props }: React.ComponentProps<"p">) {
  return (
    <p
      data-slot="field-description"
      className={cn("text-ui leading-normal text-muted-foreground group-data-[orientation=horizontal]/field:text-balance [[data-variant=legend]+&]:-mt-1.5", className)}
      {...props}
    />
  )
}

/** A hairline between fields, with an optional word in its middle ("or"). */
function FieldSeparator({ children, className, ...props }: React.ComponentProps<"div">) {
  return (
    <div data-slot="field-separator" data-content={!!children} className={cn("relative -my-1.5 h-5 text-body", className)} {...props}>
      <Separator className="absolute inset-0 top-1/2" />
      {children && (
        <span data-slot="field-separator-content" className="relative mx-auto block w-fit bg-background px-2 text-muted-foreground">
          {children}
        </span>
      )}
    </div>
  )
}

/**
 * The field's error: `children`, or the messages in `errors` (react-hook-form's
 * field errors), each once. Renders nothing when there is none. A red
 * triangle before foreground words; it opens with a 200ms height reveal
 * (Siteplane's MotionReveal as a grid-rows transition). Extra props (an `id`
 * for aria-describedby) go on its root.
 */
function FieldError({ className, children, errors, ...props }: React.ComponentProps<"div"> & { errors?: ({ message?: string } | undefined)[] }) {
  const messages = [...new Set(errors?.map((e) => e?.message).filter(Boolean))]
  const content = children ?? (messages.length > 1
    ? <ul className="ml-4 list-disc">{messages.map((m) => <li key={m}>{m}</li>)}</ul>
    : messages[0])
  if (!content) return null
  return (
    <div
      role="alert"
      data-slot="field-error"
      className={cn("grid grid-rows-[1fr] transition-[grid-template-rows] duration-200 ease-collapse starting:grid-rows-[0fr] motion-reduce:transition-none", className)}
      {...props}
    >
      <div className="min-h-0 overflow-hidden">
        <div className="flex items-start gap-1.5 text-body text-foreground">
          <AlertTriangle className="mt-0.5 size-3.5 shrink-0 text-destructive" aria-hidden />
          <div className="min-w-0">{content}</div>
        </div>
      </div>
    </div>
  )
}

export { FieldSet, FieldLegend, FieldGroup, Field, FieldContent, FieldLabel, FieldTitle, FieldDescription, FieldSeparator, FieldError }
